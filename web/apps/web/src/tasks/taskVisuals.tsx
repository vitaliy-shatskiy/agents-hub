import { Fragment, useLayoutEffect, useRef, useState } from "react";
import type { IconName } from "@agentshub/core/icons";
import { t } from "@agentshub/core/i18n/t";
import { Chip } from "../ui/Chip";
import { Icon } from "../ui/ui";

/** A type with no icon of its own gets the task's. */
const typeIcons: Record<string, IconName> = { Epic: "flag", Story: "bookmark", Feature: "bookmark", Task: "task", Bug: "bug", Decision: "compare", Research: "lamp" };
export const typeIcon = (type: string): IconName => typeIcons[type] ?? "task";

export function TypeMark({ type, word }: { type: string; word?: boolean }) {
  if (!type) return null;
  return (
    <span className="inline-flex items-center gap-1.5 align-top" title={type}>
      <Icon name={typeIcon(type)} label={word ? undefined : type} />
      {word && <span>{type}</span>}
    </span>
  );
}

/** The harness without its version and role ("claude-code_2-1-301_agent" is "claude-code"). */
export const shortAgent = (name: string) => /^(.+?)_\d+(?:[-.]\d+)*(?:_[a-z]+)?$/i.exec(name)?.[1] ?? name;

/** `squeeze`: the chip may narrow with an ellipsis; one that could not would be drawn wider than its slot. */
const labelChip = (l: string, squeeze = false) => {
  const word = squeeze ? (
    <span className="truncate" data-trunc="">
      {l}
    </span>
  ) : (
    l
  );
  const narrow = squeeze ? "min-w-0 max-w-full [&>span]:flex [&>span]:min-w-0 [&>svg]:flex-none" : undefined;
  return l === "by-agent" ? (
    <Chip tone="info" icon="terminal" iconLabel={t("tasksList.byAgentLabel")} title={t("tasksList.byAgentLabel")} className={narrow}>
      {word}
    </Chip>
  ) : l === "needs-owner" ? (
    <Chip tone="warning" icon="user-hourglass" className={narrow}>
      {word}
    </Chip>
  ) : (
    <Chip variant="tag" className={squeeze ? "min-w-0 max-w-full" : undefined}>
      {word}
    </Chip>
  );
};

/** `line`: one row that keeps its height, with the chips that fit whole and then "+N"; the title holds the full
 * list. */
export function TaskLabels({ labels, line = false }: { labels: readonly string[]; line?: boolean }) {
  if (line) return <LabelLine labels={labels} />;
  return (
    <span className="inline-flex flex-wrap gap-1 align-top">
      {labels.map((l) => (
        <Fragment key={l}>{labelChip(l)}</Fragment>
      ))}
    </span>
  );
}

/** Every chip is laid out (those past the fit hidden) and measured at its whole width. */
function LabelLine({ labels }: { labels: readonly string[] }) {
  const box = useRef<HTMLSpanElement>(null);
  const [fit, setFit] = useState(labels.length);
  useLayoutEffect(() => {
    const el = box.current;
    if (!el) return;
    const measure = () => {
      const room = el.clientWidth;
      if (room === 0) return; // Not laid out (a test DOM, a hidden pane): every chip stays.
      // A narrowed chip counts at its whole width: what its text hides is added back.
      const whole = (c: HTMLElement) => c.offsetWidth + [...c.querySelectorAll<HTMLElement>("[data-trunc]")].reduce((s, x) => s + x.scrollWidth - x.clientWidth, 0);
      const chips = [...el.querySelectorAll<HTMLElement>(":scope > [data-label]")].map(whole);
      const more = el.querySelector<HTMLElement>(":scope > [data-more]")?.offsetWidth ?? 0;
      const gap = parseFloat(getComputedStyle(el).columnGap) || 0;
      const upTo = (k: number) => chips.slice(0, k).reduce((s, w) => s + w, 0) + gap * Math.max(0, k - 1);
      if (upTo(chips.length) <= room) return setFit(chips.length);
      let k = chips.length - 1;
      while (k > 1 && upTo(k) + gap + more > room) k--;
      setFit(Math.max(k, 1));
    };
    measure();
    // Chips measured before the web font loads have the fallback font's width.
    let live = true;
    void document.fonts?.ready.then(() => live && measure());
    const ro = typeof ResizeObserver === "undefined" ? null : new ResizeObserver(measure);
    ro?.observe(el);
    return () => {
      live = false;
      ro?.disconnect();
    };
    // "+N" is measured as drawn, so a changed count is measured again.
  }, [labels.join("\n"), labels.length - fit]);
  const rest = labels.length - fit;
  const hidden = { visibility: "hidden", position: "absolute" } as const;
  return (
    <span ref={box} className="relative inline-flex w-full flex-nowrap gap-1 overflow-hidden align-top" title={labels.join(", ")} data-labels={labels.length}>
      {labels.map((l, i) => (
        <span key={l} data-label="" className={i === 0 ? "inline-flex min-w-0" : "inline-flex flex-none"} style={i < fit ? undefined : hidden} aria-hidden={i < fit ? undefined : true}>
          {labelChip(l, i === 0)}
        </span>
      ))}
      <span data-more="" className="inline-flex flex-none" style={rest > 0 ? undefined : hidden} aria-hidden={rest > 0 ? undefined : true}>
        <Chip variant="tag">{t("tasksList.labelsMore", { n: Math.max(rest, 1) })}</Chip>
      </span>
    </span>
  );
}

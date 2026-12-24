import type { KeyboardEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import { Button } from "../Button";
import { Chip } from "../Chip";
import { Icon, cx } from "../ui";
import type { VizSlot } from "../diagram/Legend";
import type { IconName } from "@agentshub/core/icons";

export interface SequenceActor {
  id: string;
  label: string;
  subtitle?: string;
  icon?: IconName;
  /** Needs a `Legend` to be read. */
  category?: VizSlot;
  state?: "built" | "planned";
  dimmed?: boolean;
  tooltip?: string;
  tag?: boolean;
}

export interface SequenceMessage {
  id?: string;
  from: string;
  to: string;
  label: string;
  kind?: "call" | "reply";
  /** `not-derived`: a step someone wrote down that no code shows; drawn as planned, announced as what it is. */
  state?: "built" | "planned" | "not-derived";
  mono?: boolean;
  tooltip?: string;
  selected?: boolean;
  dimmed?: boolean;
}

export interface SequenceSection {
  section: string;
  note?: string;
}

export interface SequenceDiagramProps {
  actors: readonly SequenceActor[];
  messages: ReadonlyArray<SequenceMessage | SequenceSection>;
  limit?: number;
  step?: number;
  onMore?: () => void;
  selectedId?: string | null;
  onSelect?: (id: string) => void;
  dimOthers?: boolean;
  label?: string;
  className?: string;
}

const COLUMN_MIN = 144;

type Row = { kind: "section"; key: string; section: SequenceSection } | { kind: "step"; key: string; no: number; m: SequenceMessage };

const isSection = (m: SequenceMessage | SequenceSection): m is SequenceSection => "section" in m;

/** A section title is drawn only with its first step, so a capped view never ends on a title. */
export function SequenceDiagram({ actors: allActors, messages, limit, step, onMore, selectedId, onSelect, dimOthers = true, label, className }: SequenceDiagramProps) {
  // The cap of six actors is the caller's: every actor given is a column.
  const actors = allActors;
  const index = new Map(actors.map((a, i): [string, number] => [a.id, i]));
  // A step naming an unknown actor still counts and is numbered (its row is empty).
  const total = messages.filter((m) => !isSection(m)).length;
  const cap = limit === undefined ? total : Math.min(limit, total);

  const rows: Row[] = [];
  let shown = 0;
  let pending: SequenceSection | null = null;
  messages.forEach((m, i) => {
    if (isSection(m)) {
      pending = m;
      return;
    }
    if (shown >= cap) return;
    if (pending) {
      rows.push({ kind: "section", key: `s${i}`, section: pending });
      pending = null;
    }
    shown += 1;
    rows.push({ kind: "step", key: m.id ?? `m${i}`, no: shown, m });
  });

  const left = total - shown;
  const cols = actors.length;
  const lastRow = rows.length + 2;

  return (
    <div className={cx("ah-seq", className)} role="group" aria-label={label ?? t("uiAtlasDiagrams.seq.label")} style={{ ["--ah-cols" as string]: cols, gridTemplateColumns: `repeat(${cols}, minmax(${COLUMN_MIN}px, 1fr))` }}>
      {actors.map((a, i) => (
        <div key={a.id} className="ah-seq__actor" style={{ gridColumn: i + 1, gridRow: 1 }}>
          <Actor actor={a} />
        </div>
      ))}
      {actors.map((a, i) => (
        <div key={`l-${a.id}`} className={cx("ah-seq__lifeline", a.state === "planned" && "ah-seq__lifeline--planned")} style={{ gridColumn: i + 1, gridRow: `2 / ${lastRow}` }} aria-hidden="true" />
      ))}
      {rows.map((r, ri) => {
        if (r.kind === "section") {
          return (
            <div key={r.key} className="ah-seq__section" role="heading" aria-level={4} style={{ gridColumn: "1 / -1", gridRow: ri + 2 }}>
              <span className="ah-seq__section-title">{r.section.section}</span>
              {r.section.note && <span className="ah-seq__section-note">{r.section.note}</span>}
            </div>
          );
        }
        const { m, no } = r;
        const a = index.get(m.from);
        const b = index.get(m.to);
        if (a === undefined || b === undefined) return null;
        const id = m.id ?? String(no);
        const lo = Math.min(a, b);
        const hi = Math.max(a, b);
        const self = a === b;
        const on = m.selected === true || (selectedId != null && id === selectedId);
        const dim = m.dimmed === true || (selectedId != null && !on && dimOthers);
        const pick = onSelect ? () => onSelect(id) : undefined;
        const onKeyDown = pick
          ? (e: KeyboardEvent<HTMLElement>) => {
              if (e.altKey || e.ctrlKey || e.metaKey) return;
              if (e.key === "Enter" || e.key === " ") {
                e.preventDefault();
                pick();
              }
            }
          : undefined;
        const name =
          (self ? t("uiAtlasDiagrams.seq.selfName", { n: no, actor: actors[a]!.label, label: m.label }) : t("uiAtlasDiagrams.seq.stepName", { n: no, from: actors[a]!.label, to: actors[b]!.label, label: m.label })) +
          (m.kind === "reply" ? `, ${t("uiAtlasDiagrams.seq.reply")}` : "") +
          (m.state === "planned" ? `, ${t("uiAtlasDiagrams.seq.planned")}` : m.state === "not-derived" ? `, ${t("uiAtlasDiagrams.seq.notDerived")}` : "");
        return (
          <div
            key={r.key}
            data-step={id}
            data-state={m.state === "planned" || m.state === "not-derived" ? m.state : undefined}
            className={cx(
              "ah-seq__msg",
              b < a && "ah-seq__msg--left",
              self && "ah-seq__msg--self",
              m.kind === "reply" && "ah-seq__msg--reply",
              (m.state === "planned" || m.state === "not-derived") && "ah-seq__msg--planned",
              on && "ah-seq__msg--selected",
              dim && "ah-seq__msg--dimmed",
              pick && "ah-seq__msg--btn",
            )}
            style={self ? { gridColumn: `${a + 1} / -1`, gridRow: ri + 2, ["--ah-span" as string]: cols - a } : { gridColumn: `${lo + 1} / ${hi + 2}`, gridRow: ri + 2, ["--ah-span" as string]: hi - lo + 1 }}
            role={pick ? "button" : "listitem"}
            tabIndex={pick ? 0 : undefined}
            aria-pressed={pick ? on : undefined}
            aria-label={name}
            title={m.tooltip}
            onClick={pick}
            onKeyDown={onKeyDown}
          >
            <div className="ah-seq__label">
              <span className={cx("ah-edge-label", on && "ah-edge-label--selected", dim && "ah-edge-label--dimmed", m.mono && "ah-mono")}>{t("uiAtlasDiagrams.seq.step", { n: no, label: m.label })}</span>
            </div>
            {self ? (
              <span className="ah-seq__self" aria-hidden="true" />
            ) : (
              <div className="ah-seq__line">
                <span className="ah-seq__head" />
              </div>
            )}
          </div>
        );
      })}
      {left > 0 && (
        <div className="ah-seq__more" style={{ gridColumn: "1 / -1", gridRow: lastRow }}>
          <span>{t("uiAtlasDiagrams.seq.showing", { n: shown, total })}</span>
          {onMore && (
            <Button small onClick={onMore}>
              {t("uiAtlasDiagrams.seq.more", { n: Math.min(step ?? cap, left) })}
            </Button>
          )}
        </div>
      )}
      <div style={{ gridColumn: "1 / -1", gridRow: lastRow + 1, height: 16 }} />
    </div>
  );
}

/** A div, never a button: the actor takes no click. */
function Actor({ actor }: { actor: SequenceActor }) {
  const planned = actor.state === "planned";
  const tag = planned && actor.tag !== false ? <Chip variant="tag">{t("uiAtlasDiagrams.seq.planned")}</Chip> : null;
  return (
    <div className={cx("ah-node", actor.subtitle && "ah-node--two", planned && "ah-node--planned", actor.dimmed && "ah-node--dimmed")} title={actor.tooltip} data-node={actor.id}>
      {actor.category && <span className={cx("ah-swatch", `ah-viz-${actor.category}`)} aria-hidden="true" />}
      {actor.icon && <Icon name={actor.icon} />}
      <span className="ah-node__text">
        <span className="ah-node__title">{actor.label}</span>
        {actor.subtitle && (
          <span className="ah-node__subline">
            <span className="ah-node__sub">{actor.subtitle}</span>
            {tag}
          </span>
        )}
      </span>
      {!actor.subtitle && tag}
    </div>
  );
}

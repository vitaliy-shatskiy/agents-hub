import { t } from "@agentshub/core/i18n/t";
import { cx } from "./ui";
import { Chip } from "./Chip";
import { CodeLines } from "./CodeLines";
import { lineMarks, type DiffMark } from "./lineDiff";
import { Textarea } from "./FieldSlot";
import { Provenance, type ProvenanceProps } from "./Note";

export type ConflictChoice = "mine" | "theirs" | "merge";

export interface ConflictLabels {
  mine?: string;
  theirs?: string;
  keepMine?: string;
  takeTheirs?: string;
  merge?: string;
  kept?: string;
}

/** Choosing saves nothing; the dialog applies all fields at once. `only` leaves one side choosable, the other
 * disabled with `onlyWhy`. */
export function ConflictField({
  field,
  mine,
  theirs,
  mineBy,
  theirsBy,
  text,
  choice,
  onChoice,
  merged,
  onMerged,
  only,
  onlyWhy,
  labels,
}: {
  field: string;
  mine: string;
  theirs: string;
  mineBy: ProvenanceProps;
  theirsBy: ProvenanceProps;
  text: boolean;
  choice: ConflictChoice | null;
  onChoice: (c: ConflictChoice) => void;
  merged?: string;
  onMerged?: (t: string) => void;
  only?: "mine" | "theirs";
  onlyWhy?: string;
  labels?: ConflictLabels;
}) {
  const options: { id: ConflictChoice; label: string }[] = [
    { id: "mine", label: labels?.keepMine ?? t("uiRecord.conflict.keepMine") },
    { id: "theirs", label: labels?.takeTheirs ?? t("uiRecord.conflict.takeTheirs") },
    ...(text && !only ? [{ id: "merge" as const, label: labels?.merge ?? t("uiRecord.conflict.merge") }] : []),
  ];
  const disabled = (id: ConflictChoice) => only !== undefined && id !== only;
  const stop = options.find((o) => o.id === choice && !disabled(o.id)) ?? options.find((o) => !disabled(o.id));
  const [markMine, markTheirs] = text ? lineMarks(mine, theirs) : [{}, {}];
  const lines = (value: string, marks: Record<number, DiffMark>) => value.split("\n").map((l, i) => ({ text: l, mark: marks[i + 1] }));

  function side(id: "mine" | "theirs", name: string, value: string, by: ProvenanceProps, marks: Record<number, DiffMark>) {
    const kept = choice === id;
    return (
      <div className={cx("ah-conflict__side", kept && "ah-conflict__side--chosen", choice !== null && choice !== id && choice !== "merge" && "ah-conflict__side--dropped")}>
        <div className="ah-conflict__who">
          <span className="ah-conflict__name">{name}</span>
          <Provenance {...by} />
          {kept && (
            <Chip tone="info" icon="checkmark">
              {labels?.kept ?? t("uiRecord.conflict.kept")}
            </Chip>
          )}
        </div>
        {text ? <CodeLines label={`${name}: ${field}`} lines={lines(value, marks)} wrap /> : <div className="ah-conflict__value">{value}</div>}
      </div>
    );
  }

  return (
    <section className="ah-conflict" aria-label={field}>
      {only && onlyWhy && <p className="ah-field__msg">{onlyWhy}</p>}
      <div className="ah-slot__head">
        <h4 className="ah-slot__title">{field}</h4>
        <span className="ah-slot__rule" />
        <div className="ah-seg" role="radiogroup" aria-label={t("uiRecord.conflict.group", { field })}>
          {options.map((o) => (
            <button
              key={o.id}
              type="button"
              role="radio"
              className="ah-seg__item"
              data-seg={o.id}
              aria-checked={choice === o.id}
              disabled={disabled(o.id)}
              title={disabled(o.id) ? onlyWhy : undefined}
              tabIndex={stop?.id === o.id ? 0 : -1}
              onClick={() => onChoice(o.id)}
            >
              <span>{o.label}</span>
            </button>
          ))}
        </div>
      </div>
      <div className="ah-conflict__sides">
        {side("mine", labels?.mine ?? t("uiRecord.conflict.mine"), mine, mineBy, markMine)}
        {side("theirs", labels?.theirs ?? t("uiRecord.conflict.theirs"), theirs, theirsBy, markTheirs)}
      </div>
      {text && choice === "merge" && <Textarea mono label={t("uiRecord.conflict.merged")} value={merged ?? mine} onChange={(e) => onMerged?.(e.target.value)} />}
    </section>
  );
}

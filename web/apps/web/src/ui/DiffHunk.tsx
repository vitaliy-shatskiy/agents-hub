import { t } from "@agentshub/core/i18n/t";
import { CodeBlock } from "./CodeBlock";
import type { DiffMark } from "./lineDiff";
import { cx, Icon } from "./ui";

export interface DiffHunkProps {
  range: string;
  added: number;
  removed: number;
  terms: string[];
  open: boolean;
  onToggle: () => void;
  code: string;
  marks: Record<number, Exclude<DiffMark, "changed">>;
  none?: string;
  lang?: "text" | "json";
  wrap?: boolean;
}

/** Order and open state belong to the caller. */
export function DiffHunk({ range, added, removed, terms, open, onToggle, code, marks, none, lang = "text", wrap = true }: DiffHunkProps) {
  return (
    <section className={cx("ah-hunk", open && "ah-hunk--open", terms.length > 0 && "ah-hunk--match")} aria-label={terms.length ? t("uiRecord.hunk.named", { range, terms: terms.join(", ") }) : range}>
      <button type="button" className="ah-hunk__head" aria-expanded={open} onClick={onToggle}>
        <Icon name={open ? "chevron-down" : "chevron-right"} />
        <span className="ah-mono ah-hunk__range">{range}</span>
        <span className="ah-hunk__count">
          <span className="ah-hunk__add" aria-label={t("uiRecord.hunk.added", { n: added })}>
            +{added}
          </span>
          <span className="ah-hunk__del" aria-label={t("uiRecord.hunk.removed", { n: removed })}>
            -{removed}
          </span>
        </span>
        {terms.length ? (
          <span className="ah-hunk__terms">
            {terms.map((term, i) => (
              <span key={i} className="ah-hunk__term">
                {term}
              </span>
            ))}
          </span>
        ) : (
          <span className="ah-hunk__none">{none ?? t("uiRecord.hunk.none")}</span>
        )}
      </button>
      {open && <CodeBlock code={code} lang={lang} diff={marks} lineNumbers={false} copy={false} wrap={wrap} className="ah-hunk__code" />}
    </section>
  );
}

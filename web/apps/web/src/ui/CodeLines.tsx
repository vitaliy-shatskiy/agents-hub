import type { CSSProperties } from "react";
import type { DiffMark } from "./lineDiff";
import { cx } from "./ui";

const markChar: Record<DiffMark, string> = { added: "+", removed: "-", changed: "~" };

export interface CodeLine {
  text: string;
  mark?: DiffMark;
}

export interface CodeLinesProps {
  lines: CodeLine[];
  wrap?: boolean;
  numbers?: boolean;
  className?: string;
  label: string;
}

export function CodeLines({ lines, wrap, numbers = true, className, label }: CodeLinesProps) {
  const marked = lines.some((l) => l.mark);
  return (
    <div className={cx("ah-code", !numbers && !marked && "ah-code--plain", wrap && "ah-code--wrap", className)} role="group" aria-label={label}>
      <div className="ah-code__scroll" tabIndex={0}>
        <pre className="ah-code__lines" style={{ "--ah-ln": String(lines.length).length } as CSSProperties}>
          {lines.map((l, i) => (
            <div key={i} className={cx("ah-code__line", l.mark && `ah-code__line--${l.mark}`)}>
              {numbers && (
                <span className="ah-code__ln" aria-hidden>
                  {i + 1}
                </span>
              )}
              {marked && <span className="ah-code__mark">{l.mark ? markChar[l.mark] : " "}</span>}
              <span className="ah-code__text">{l.text.length ? l.text : " "}</span>
            </div>
          ))}
        </pre>
      </div>
    </div>
  );
}

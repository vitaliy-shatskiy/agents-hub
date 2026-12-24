import { useEffect, useMemo, useState, type CSSProperties, type KeyboardEvent } from "react";
import { t } from "@agentshub/core/i18n/t";
import type { DiffMark } from "./lineDiff";
import { cx, Icon } from "./ui";

const markChar: Record<DiffMark, string> = { added: "+", removed: "-", changed: "~" };

type Token = [type: string, text: string];

const json = /("(?:\\.|[^"\\\n])*")(\s*:)?|(-?\b\d+(?:\.\d+)?(?:[eE][+-]?\d+)?\b)|\b(true|false|null)\b/g;

/** A line's tokens put together are the line, character for character: colouring never changes the text. */
export function tokenize(code: string, lang: "text" | "json"): Token[][] {
  const out: Token[] = [];
  const push = (text: string, type = "") => text && out.push([type, text]);
  let last = 0;
  if (lang === "json") {
    json.lastIndex = 0;
    for (let m = json.exec(code); m; m = json.exec(code)) {
      push(code.slice(last, m.index));
      if (m[1]) {
        push(m[1], m[2] ? "property" : "string");
        if (m[2]) push(m[2]);
      } else if (m[3]) push(m[3], "number");
      else push(m[4]!, "keyword");
      last = json.lastIndex;
    }
  }
  push(code.slice(last));
  const lines: Token[][] = [[]];
  for (const [type, text] of out) {
    text.split("\n").forEach((part, i) => {
      if (i > 0) lines.push([]);
      if (part) lines[lines.length - 1]!.push([type, part]);
    });
  }
  return lines;
}

export interface CodeBlockProps {
  code: string;
  lang?: "text" | "json";
  title?: string;
  startLine?: number;
  highlight?: number[];
  diff?: Record<number, DiffMark>;
  lineNumbers?: boolean;
  wrap?: boolean;
  maxHeight?: number | false;
  copy?: boolean;
  onLineClick?: (line: number) => void;
  className?: string;
}

/** Only one final newline is not a line. */
export function CodeBlock({ code, lang = "text", title, startLine = 1, highlight = [], diff, lineNumbers = true, wrap, maxHeight, copy = true, onLineClick, className }: CodeBlockProps) {
  const shown = code.replace(/\n$/, "");
  const lines = useMemo(() => tokenize(shown, lang), [shown, lang]);
  const [copied, setCopied] = useState(false);
  useEffect(() => {
    if (!copied) return;
    const timer = setTimeout(() => setCopied(false), 1200);
    return () => clearTimeout(timer);
  }, [copied]);

  const copyCode = () => {
    // Announced only when the clipboard took it.
    navigator.clipboard?.writeText(code).then(
      () => setCopied(true),
      () => undefined,
    );
  };
  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (!onLineClick || (e.key !== "ArrowDown" && e.key !== "ArrowUp") || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey) return;
    e.preventDefault();
    const down = e.key === "ArrowDown";
    const current = highlight.length ? (down ? Math.max(...highlight) : Math.min(...highlight)) : startLine - 1;
    onLineClick(Math.max(startLine, Math.min(startLine + lines.length - 1, current + (down ? 1 : -1))));
  };
  const marked = diff !== undefined;
  return (
    <div className={cx("ah-code", !lineNumbers && !marked && "ah-code--plain", wrap && "ah-code--wrap", className)} role="group" aria-label={title ? t("uiRecord.code.titled", { title }) : t("uiRecord.code.label")}>
      {(title || copy) && (
        <div className="ah-code__header">
          <span className="ah-code__title">{title ?? ""}</span>
          <span>{lang}</span>
          {copy && (
            <button type="button" className="ah-code__copy" aria-label={copied ? t("common.copied") : t("uiRecord.code.copy")} title={copied ? t("common.copied") : t("uiRecord.code.copy")} onClick={copyCode}>
              <Icon name={copied ? "checkmark" : "copy"} />
            </button>
          )}
          <span className="ah-visually-hidden" role="status" aria-live="polite">
            {copied ? t("common.copied") : ""}
          </span>
        </div>
      )}
      <div className="ah-code__scroll" style={typeof maxHeight === "number" ? { maxHeight } : undefined} tabIndex={0} onKeyDown={onKeyDown}>
        <pre className="ah-code__lines" style={{ "--ah-ln": String(startLine + lines.length - 1).length } as CSSProperties}>
          {lines.map((line, i) => {
            const no = startLine + i;
            const mark = diff?.[no];
            return (
              <div key={i} className={cx("ah-code__line", highlight.includes(no) && "ah-code__line--hl", mark && `ah-code__line--${mark}`, onLineClick && "ah-code__line--pick")} onClick={onLineClick ? () => onLineClick(no) : undefined}>
                {lineNumbers && (
                  <span className="ah-code__ln" aria-hidden>
                    {no}
                  </span>
                )}
                {marked && <span className="ah-code__mark">{mark ? markChar[mark] : " "}</span>}
                <span className="ah-code__text">
                  {line.map(([type, text], j) =>
                    type ? (
                      <span key={j} className={`ah-tok-${type}`}>
                        {text}
                      </span>
                    ) : (
                      text
                    ),
                  )}
                </span>
              </div>
            );
          })}
        </pre>
      </div>
    </div>
  );
}

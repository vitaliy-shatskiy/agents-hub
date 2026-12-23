import { useId, type ReactNode, type TextareaHTMLAttributes } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";
import { Button } from "./Button";
import { Chip } from "./Chip";

function inlineMarks(text: string): ReactNode[] {
  return text.split(/(`[^`]+`|\*\*[^*]+\*\*|\[\[[^\]]+\]\])/g).map((s, i) => {
    if (s.startsWith("`") && s.length > 2) return <code key={i}>{s.slice(1, -1)}</code>;
    if (s.startsWith("[[") && s.length > 4)
      return (
        <span key={i} className="ah-wikilink">
          {s}
        </span>
      );
    if (s.startsWith("**") && s.length > 4) return <strong key={i}>{s.slice(2, -2)}</strong>;
    return s;
  });
}

type Block = { type: "ul" | "ol"; items: string[] } | { type: "h"; text: string } | { type: "q"; text: string } | { type: "p"; text: string; closed?: boolean };

function blocksOf(text: string): Block[] {
  const blocks: Block[] = [];
  let list: Block | null = null;
  for (const ln of text.split("\n")) {
    let m: RegExpExecArray | null;
    if ((m = /^\s*[-*]\s+(.*)$/.exec(ln))) {
      if (list?.type !== "ul") blocks.push((list = { type: "ul", items: [] }));
      (list as { items: string[] }).items.push(m[1]!);
      continue;
    }
    if ((m = /^\s*\d+[.)]\s+(.*)$/.exec(ln))) {
      if (list?.type !== "ol") blocks.push((list = { type: "ol", items: [] }));
      (list as { items: string[] }).items.push(m[1]!);
      continue;
    }
    list = null;
    const last = blocks[blocks.length - 1];
    if (!ln.trim()) {
      if (last?.type === "p") last.closed = true;
      continue;
    }
    if ((m = /^#{1,4}\s+(.*)$/.exec(ln))) blocks.push({ type: "h", text: m[1]! });
    else if ((m = /^>\s?(.*)$/.exec(ln))) blocks.push({ type: "q", text: m[1]! });
    else if (last?.type === "p" && !last.closed) last.text += ` ${ln.trim()}`;
    else blocks.push({ type: "p", text: ln.trim() });
  }
  return blocks;
}

export function Prose({ text, inline, className, children }: { text?: string; inline?: boolean; className?: string; children?: ReactNode }) {
  if (inline) return <span className={cx("ah-inline", className)}>{inlineMarks(text ?? "")}</span>;
  if (text === undefined) return <div className={cx("ah-prose", className)}>{children}</div>;
  return (
    <div className={cx("ah-prose", className)}>
      {blocksOf(text).map((b, i) => {
        if ("items" in b) {
          const List = b.type;
          return (
            <List key={i}>
              {b.items.map((it, j) => (
                <li key={j}>{inlineMarks(it)}</li>
              ))}
            </List>
          );
        }
        if (b.type === "h") return <h4 key={i}>{inlineMarks(b.text)}</h4>;
        if (b.type === "q") return <blockquote key={i}>{inlineMarks(b.text)}</blockquote>;
        return <p key={i}>{inlineMarks(b.text)}</p>;
      })}
    </div>
  );
}

export function Textarea({ label, hint, invalid, mono, className, id, ...rest }: { label?: string; hint?: string; invalid?: boolean; mono?: boolean } & TextareaHTMLAttributes<HTMLTextAreaElement>) {
  const auto = useId();
  const fieldId = id ?? auto;
  return (
    <div className={cx("ah-field", className)}>
      {label && (
        <label className="ah-field__label" htmlFor={fieldId}>
          {label}
        </label>
      )}
      <textarea
        rows={4}
        spellCheck={false}
        {...rest}
        id={fieldId}
        className={cx("ah-textarea", invalid && "ah-textarea--invalid", mono && "ah-textarea--mono")}
        aria-invalid={invalid || undefined}
        aria-describedby={hint ? `${fieldId}-msg` : undefined}
      />
      {hint && (
        <div id={`${fieldId}-msg`} className={cx("ah-field__msg", invalid && "ah-field__msg--error")}>
          {invalid && <Icon name="exception" size={12} />}
          {hint}
        </div>
      )}
    </div>
  );
}

/** `waiting` marks a Save that waits for sign-in (D120). */
export function FieldSlot({
  title,
  note,
  readOnly,
  locked,
  onLockedClick,
  editing,
  onEdit,
  children,
  editor,
  notice,
  waiting,
}: {
  title: string;
  note?: string;
  readOnly?: boolean;
  locked?: string | null;
  onLockedClick?: () => void;
  editing: boolean;
  onEdit: () => void;
  children: ReactNode;
  editor?: ReactNode;
  notice?: ReactNode;
  waiting?: boolean;
}) {
  const on = editing && !readOnly && !locked;
  return (
    <section className={cx("ah-slot", on && "ah-slot--editing")} aria-label={title}>
      <div className="ah-slot__head">
        <h4 className="ah-slot__title">{title}</h4>
        {note && <span className="ah-slot__note">{note}</span>}
        {waiting && (
          <Chip tone="warning" icon="time" title={t("uiRecord.slot.waitingTip")}>
            {t("uiRecord.slot.waiting")}
          </Chip>
        )}
        <span className="ah-slot__rule" />
        {!readOnly && !on && (
          <Button variant="ghost" small icon="pencil" locked={locked} onLockedClick={onLockedClick} onClick={onEdit}>
            {t("uiRecord.slot.edit")}
          </Button>
        )}
      </div>
      {on && notice}
      {on ? (editor ?? children) : children}
    </section>
  );
}

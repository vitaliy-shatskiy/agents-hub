import type { ReactNode } from "react";
import { Kbd } from "./Kbd";
import "./layout.css";

export interface Hint {
  keys: string;
  label: string;
  /** Without it the hint is plain text: only for keys with no single action. */
  onClick?: () => void;
}

export function ShortcutHints({ items }: { items: readonly Hint[] }) {
  if (items.length === 0) return null;
  return (
    <div className="ah-hints">
      {items.map((h) =>
        h.onClick ? (
          <button key={`${h.keys} ${h.label}`} type="button" className="ah-hints__item ah-hints__item--btn" onClick={h.onClick}>
            <Kbd>{h.keys}</Kbd>
            {h.label}
          </button>
        ) : (
          <span key={`${h.keys} ${h.label}`} className="ah-hints__item">
            <Kbd>{h.keys}</Kbd>
            {h.label}
          </span>
        ),
      )}
    </div>
  );
}

/** A narrow island keeps the count and drops the hints. */
export function FooterLine({ text, hints = [] }: { text?: ReactNode; hints?: readonly Hint[] }) {
  return (
    <div className="ah-footline" data-footline="">
      {text != null && (
        <span className="ah-footline__text" data-footer-count="">
          {text}
        </span>
      )}
      {hints.length > 0 && (
        <div className="ah-footline__hints" data-footer-hints="">
          <ShortcutHints items={hints} />
        </div>
      )}
    </div>
  );
}

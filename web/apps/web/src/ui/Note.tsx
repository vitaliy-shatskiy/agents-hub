import { useEffect, useRef, useState } from "react";
import { t } from "@agentshub/core/i18n/t";
import { cx, Icon } from "./ui";
import { Chip } from "./Chip";
import { Prose } from "./FieldSlot";

export type SessionState = "active" | "idle" | "waiting" | "error" | "offline";

/** A long id shows its source and first 8 characters ("site · 355a1b2c"), a bare one its first 8; a short one
 * stays. */
export function sessionLabel(id: string): string {
  if (id.length <= 12) return id;
  const m = /^([a-z][\w-]*):(.+)$/i.exec(id);
  return m ? `${m[1]} · ${m[2]!.slice(0, 8)}` : id.slice(0, 8);
}

/** `full`: the whole id when `id` is its short form. The tooltip and accessible name carry it and a click copies
 * it. */
export function SessionChip({ id, full, state = "idle", showState, onClick }: { id: string; full?: string; state?: SessionState; showState?: boolean; onClick?: () => void }) {
  const [copied, setCopied] = useState<"done" | "failed" | null>(null);
  const timer = useRef<number | undefined>(undefined);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  const whole = full ?? id;
  const shown = sessionLabel(whole);
  const word = t(`uiRecord.session.${state}`);
  const name = t("uiRecord.session.label", { id: whole, state: word });
  const kids = (
    <>
      <span className="ah-session__dot" aria-hidden />
      <span>{shown}</span>
      {showState && <span className="ah-session__state">{word}</span>}
    </>
  );
  const cls = cx("ah-session", `ah-session--${state}`);
  if (onClick)
    return (
      <button type="button" className={cls} title={name} aria-label={name} onClick={onClick}>
        {kids}
      </button>
    );
  if (shown !== whole) {
    const show = (v: "done" | "failed") => {
      setCopied(v);
      window.clearTimeout(timer.current);
      timer.current = window.setTimeout(() => setCopied(null), 1500);
    };
    const copy = () => {
      let w: Promise<void> | undefined;
      try {
        w = navigator.clipboard?.writeText(whole);
      } catch {
        w = undefined; // A clipboard that throws is a blocked one.
      }
      if (!w || typeof w.then !== "function") return show("failed");
      w.then(
        () => show("done"),
        () => show("failed"),
      );
    };
    const tip = t("uiRecord.session.copyTip", { name });
    return (
      <button type="button" className={cls} title={tip} aria-label={tip} onClick={copy}>
        {kids}
        {copied && (
          // inline-flex: the kit's icon is a block, which in a plain span wraps under the chip.
          <span className="ah-session__state inline-flex items-center gap-1" aria-hidden>
            <Icon name={copied === "done" ? "checkmark" : "warning-empty"} size={12} /> {t(copied === "done" ? "common.copied" : "common.notCopied")}
          </span>
        )}
        <span className="ah-visually-hidden" role="status">
          {copied === "done" ? t("common.copiedStatus") : copied === "failed" ? t("common.notCopiedStatus") : ""}
        </span>
      </button>
    );
  }
  return (
    <span className={cls} title={name} aria-label={name}>
      {kids}
    </span>
  );
}

export interface ProvenanceProps {
  who: string;
  kind: "owner" | "agent";
  session?: string | null;
  sessionFull?: string | null;
  account?: string | null;
  model?: string | null;
  tokens?: number | null;
  at?: string;
}

export function Provenance({ who, kind, session, sessionFull, account, model, tokens, at }: ProvenanceProps) {
  return (
    <span className="ah-prov">
      <span className="ah-prov__who">
        <Icon name={kind === "owner" ? "user" : "agents"} size={12} />
        <span>{who}</span>
      </span>
      {session && <SessionChip id={session} full={sessionFull ?? undefined} />}
      {account && <span className="ah-prov__item">{account}</span>}
      {model && <span className="ah-prov__item ah-mono">{model}</span>}
      {tokens != null && <span className="ah-prov__item ah-mono">{t("uiRecord.prov.tokens", { n: tokens })}</span>}
      {at && <time className="ah-prov__item ah-mono">{at}</time>}
    </span>
  );
}

/** Append-only: no edit, no delete. */
export function Note({ text, by, question }: { text: string; by: ProvenanceProps; question?: boolean }) {
  return (
    <article className="ah-note">
      {question && (
        <Chip tone="warning" icon="user-hourglass" className="ah-note__kind">
          {t("uiRecord.note.question")}
        </Chip>
      )}
      <Prose text={text} />
      <Provenance {...by} />
    </article>
  );
}

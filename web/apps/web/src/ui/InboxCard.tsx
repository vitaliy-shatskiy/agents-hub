import { t } from "@agentshub/core/i18n/t";
import type { Priority as PriorityLevel } from "@agentshub/core/tasks/vocab";
import { cx, Icon } from "./ui";
import { Button } from "./Button";
import { SessionChip } from "./Note";
import { ProjectBadge } from "./ProjectBadge";
import { Priority } from "./TaskStatus";
import "./layout.css";

export interface InboxCardProps {
  code: string;
  color: number | null;
  work: boolean;
  priority: PriorityLevel;
  since: string;
  title: string;
  question: string | null;
  askedBy: string;
  askedKind: "owner" | "agent";
  session: string | null;
  sessionFull?: string | null;
  selected: boolean;
  active: boolean;
  onSelect: () => void;
  onOpen: () => void;
  onAnswer: () => void;
  answerLocked?: string | null;
  onLockedClick?: () => void;
}

/** The title is the card's button and covers the card: the first click selects, a click on the selected card
 * opens. */
export function InboxCard(p: InboxCardProps) {
  return (
    <article className={cx("ah-inbox", p.selected && "ah-inbox--selected", p.selected && p.active && "ah-inbox--active")} aria-label={t("uiFrame.card", { code: p.code, title: p.title })} aria-current={p.selected ? "true" : undefined}>
      <div className="ah-inbox__meta">
        <ProjectBadge color={p.color} code={p.code} work={p.work} />
        <Priority value={p.priority} />
        <span className="ah-inbox__since" title={t("uiFrame.asked", { since: p.since })}>
          {p.since}
        </span>
      </div>
      <h3 className="ah-inbox__head">
        <button type="button" className="ah-inbox__title" onClick={() => (p.selected ? p.onOpen() : p.onSelect())}>
          <span className="ah-inbox__tl">{p.title}</span>
        </button>
      </h3>
      {p.question && <p className="ah-inbox__question">{p.question}</p>}
      <div className="ah-inbox__foot">
        <span className="ah-inbox__by">
          <Icon name={p.askedKind === "owner" ? "user" : "agents"} />
          <span title={p.askedBy}>{p.askedBy}</span>
        </span>
        {p.session && <SessionChip id={p.session} full={p.sessionFull ?? undefined} state="waiting" />}
        <Button small className="ah-inbox__answer" locked={p.answerLocked} onLockedClick={p.onLockedClick} onClick={p.onAnswer}>
          {t("uiFrame.answer")}
        </Button>
      </div>
    </article>
  );
}

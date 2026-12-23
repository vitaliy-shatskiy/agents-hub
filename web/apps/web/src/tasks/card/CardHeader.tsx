import { WriteButton, WritePriority, WriteStatus } from "../../shell/WriteButton";
import { useState, type MutableRefObject, type ReactNode } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import { formatDateTime } from "@agentshub/core/format/dates";
import { t } from "@agentshub/core/i18n/t";
import { fromGql, type DisplayStatus, type Priority as PriorityLevel, type StoredStatus } from "@agentshub/core/tasks/vocab";
import { useStore } from "../../state";
import { toast } from "../../shell/toasts";
import { Button } from "../../ui/Button";
import { Chip } from "../../ui/Chip";
import { SessionChip } from "../../ui/Note";
import { ProjectBadge } from "../../ui/ProjectBadge";
import { Banner, Icon, InlineStatus } from "../../ui/ui";
import { AnswerDialog, type AnswerTarget } from "../dialogs/AnswerDialog";
import { openTask } from "../tabs";
import { TypeMark } from "../taskVisuals";
import { useStatusChange } from "../useStatusChange";
import type { CardHeaderReleaseMutation } from "./__generated__/CardHeaderReleaseMutation.graphql";
import { TitleEditor, type FieldHost } from "./FieldEditors";
import type { CardHeaderWaitingQuery, CardHeaderWaitingQuery$data } from "./__generated__/CardHeaderWaitingQuery.graphql";
import { fieldEdits, waitingFields } from "./fieldEdits";
import { saveField } from "./useFieldEdit";
import { commit, provenanceOf, readTask, reasonOf } from "./writes";

export interface HeaderTask {
  id: string;
  displayId: string;
  type: string;
  title: string;
  status: string;
  storedStatus: string;
  isBlocked: boolean;
  priority: string;
  size: string | null | undefined;
  hours: number | null | undefined;
  deferUntil: string | null | undefined;
  externalSystem: string | null | undefined;
  externalId: string | null | undefined;
  claimedBy: string | null | undefined;
  waitingForOwner: boolean;
  description: string | null | undefined;
  revision: number;
  createdAt: string;
  blockedReason: readonly string[];
  work: boolean;
  project: { key: string; name: string; colourSlot: number | null | undefined };
  stats: { created: { at: string; agent?: string | null; session?: string | null } };
  origin: { type: string; outgoing: boolean; otherDisplayId: string }[];
}

const blocksOther = (l: { type: string; outgoing: boolean }) => (l.outgoing && (l.type === "blocks" || l.type === "conditional-blocks")) || (!l.outgoing && l.type === "waits-for");

/** Bounds the pages read to find the task's question. */
const waitingPages = 20;

const waitingQuery = graphql`
  # the links select what the card's LinksPanel reads: they are stored on the same task record
  query CardHeaderWaitingQuery($projects: [String!], $after: String) {
    waitingForMe(projects: $projects, first: 50, after: $after) {
      pageInfo {
        hasNextPage
        endCursor
      }
      edges {
        node {
          question
          contextNote
          task {
            id
            links(first: 100) {
              items {
                linkId
                type
                outgoing
                readiness
                otherDisplayId
                other {
                  displayId
                  title
                  status
                  work
                  project {
                    colourSlot
                  }
                }
              }
            }
          }
        }
      }
    }
  }
`;

const targetOf = (task: HeaderTask, question: string | null, contextNote: string | null, links: readonly { type: string; outgoing: boolean; otherDisplayId: string; other?: { title: string } | null }[]): AnswerTarget => ({
  id: task.id,
  code: task.displayId,
  title: task.title,
  revision: task.revision,
  question,
  contextNote,
  blocks: links.filter(blocksOther).map((l) => ({ code: l.otherDisplayId, title: l.other?.title ?? null })),
});

/** Without the hub's answer the description's first paragraph is the question (D133); no context note. */
const fallbackTarget = (task: HeaderTask) => targetOf(task, task.description?.split(/\n\s*\n/)[0]?.trim() || null, null, task.origin);

/** D133: the question is the description's first paragraph, else the newest note; the context note is the newest
 * note when it is not the question. */
async function answerTarget(env: IEnvironment, task: HeaderTask): Promise<AnswerTarget> {
  let after: string | null = null;
  for (let page = 0; page < waitingPages; page++) {
    const d: CardHeaderWaitingQuery$data | undefined = await fetchQuery<CardHeaderWaitingQuery>(env, waitingQuery, { projects: [task.project.key], after }, { fetchPolicy: "network-only" }).toPromise();
    if (!d) break;
    const item = d.waitingForMe.edges.find((e) => e.node.task.id === task.id)?.node;
    if (item) return targetOf(task, item.question ?? null, item.contextNote ?? null, item.task.links.items);
    if (!d.waitingForMe.pageInfo.hasNextPage) break;
    after = d.waitingForMe.pageInfo.endCursor ?? null;
  }
  return fallbackTarget(task);
}

const releaseMutation = graphql`
  mutation CardHeaderReleaseMutation($id: ID!, $revision: Long!) {
    releaseTask(id: $id, revision: $revision) {
      id
      revision
      claimedBy
      status
      storedStatus
      updatedAt
    }
  }
`;

function withLinks(line: string): ReactNode[] {
  return line.split(/([A-Za-z][A-Za-z0-9]*-\d+)/g).map((part, i) =>
    i % 2 === 1 ? (
      <button key={i} type="button" className="ah-link ah-mono" onClick={() => openTask(part)}>
        {part}
      </button>
    ) : (
      part
    ),
  );
}

export function CardHeader({ task, host, titleStart, titleEditing }: { task: HeaderTask; host: FieldHost; titleStart: MutableRefObject<(() => void) | null>; titleEditing: MutableRefObject<boolean> }) {
  const env = useRelayEnvironment();
  const status = useStatusChange();
  const [line, setLine] = useState<{ tone: "warning" | "error" | "success"; text: string; again?: () => void } | null>(null);
  const code = task.displayId;

  const copy = () => {
    void navigator.clipboard?.writeText(code);
    toast({ tone: "success", title: t("common.copied"), text: t("tasksCard.head.copied", { code }) });
  };

  const changeStatus = async (to: DisplayStatus) => {
    setLine(null);
    const r = await status.change({ id: task.id, code, revision: task.revision, status: fromGql(task.status), stored: fromGql(task.storedStatus) as StoredStatus, isBlocked: task.isBlocked }, to);
    if (typeof r === "object") setLine({ tone: "warning", text: t("tasksCard.head.statusConflict", { who: provenanceOf(r.by).who }) });
  };

  // A priority pick is a Save (D120): queued, and a conflict is said inline with "Set again".
  const setPriority = async (p: PriorityLevel, at: { base: string | null; revision: number } = { base: task.priority, revision: task.revision }) => {
    setLine(null);
    const label = t("tasksCard.field.of", { field: t("tasksCard.field.priority"), code });
    const onReopen = (o: { theirs: string | null; by: { who: string } }) => setLine({ tone: "warning", text: t("tasksCard.conflict.inline", { who: o.by.who }), again: () => void setAgain(p) });
    try {
      await saveField(env, { taskId: task.id, field: "priority", label, base: at.base, mine: p, revision: at.revision, onReopen });
    } catch (e) {
      setLine({ tone: "error", text: t("tasksCard.edit.failed", { reason: reasonOf(e) }) });
    }
  };
  // Against the priority and revision stored now, never those the first pick conflicted with.
  const setAgain = async (p: PriorityLevel) => {
    setLine(null);
    try {
      const now = await readTask(env, task.id);
      await setPriority(p, { base: now.priority ?? null, revision: now.revision });
    } catch (e) {
      setLine({ tone: "error", text: t("tasksCard.edit.failed", { reason: reasonOf(e) }) });
    }
  };
  const priorityWaits = fieldEdits.isWaiting(useStore(waitingFields), task.id, "priority");

  const release = () => {
    setLine(null);
    commit<CardHeaderReleaseMutation>(env, releaseMutation, { id: task.id, revision: task.revision }).then(
      () => setLine({ tone: "success", text: t("tasksCard.head.released", { code }) }),
      (e: unknown) => setLine({ tone: "error", text: t("tasksCard.head.releaseFailed", { reason: reasonOf(e) }) }),
    );
  };

  const origin = task.origin.find((l) => l.type === "discovered-from" && l.outgoing);
  const created = provenanceOf(task.stats.created);
  const [answering, setAnswering] = useState<AnswerTarget | null>(null);
  const answer = () => void answerTarget(env, task).then(setAnswering, () => setAnswering(fallbackTarget(task)));

  return (
    <header className="flex flex-col gap-2">
      <div className="flex flex-wrap items-center gap-2">
        <ProjectBadge color={task.project.colourSlot ?? null} code={code} name={task.project.name} short work={task.work} />
        <span className="inline-flex" data-card-id>
          <Button small variant="ghost" icon="copy" iconOnly label={t("tasksCard.head.copyId", { code })} onClick={copy} />
        </span>
        <TypeMark type={task.type} word />
        {task.externalSystem && task.externalId && (
          <Chip icon="link" title={t("tasksCard.head.externalTip")}>
            {t("tasksCard.head.external", { system: task.externalSystem, id: task.externalId })}
          </Chip>
        )}
        <span className="ah-secondary ml-auto">
          {t("tasksCard.head.created")} <span className="ah-mono">{formatDateTime(new Date(task.createdAt))}</span>
        </span>
      </div>
      <TitleEditor host={host} value={task.title} startRef={titleStart} editingRef={titleEditing} />
      {origin && (
        <p className="ah-secondary flex min-h-5 flex-wrap items-center gap-1.5">
          <Icon name="agents" size={12} />
          <span>{t("tasksCard.head.originFrom", { who: created.who })}</span>
          <button type="button" className="ah-link ah-mono" onClick={() => openTask(origin.otherDisplayId)}>
            {origin.otherDisplayId}
          </button>
          {created.session && (
            <>
              <span>{t("tasksCard.head.originIn")}</span>
              <SessionChip id={created.session} />
            </>
          )}
        </p>
      )}
      <div className="flex flex-wrap items-center gap-2">
        <span data-card-key="status">
          <WriteStatus status={fromGql(task.status)} deferUntil={task.deferUntil ?? null} blockedReason={[...task.blockedReason]} onChange={(s) => void changeStatus(s)} />
        </span>
        <span data-card-key="priority">
          <WritePriority value={task.priority as PriorityLevel} onChange={(p) => void setPriority(p)} />
        </span>
        {priorityWaits && (
          <Chip tone="warning" icon="time" title={t("uiRecord.slot.waitingTip")}>
            {t("uiRecord.slot.waiting")}
          </Chip>
        )}
        {task.size && (
          <span>
            <span className="ah-secondary">{t("tasksCard.head.size")}</span> {task.size}
          </span>
        )}
        {task.hours != null && (
          <span>
            <span className="ah-secondary">{t("tasksCard.head.hours")}</span> <span className="ah-mono">{task.hours}</span>
          </span>
        )}
        {task.claimedBy && (
          <>
            <span className="ah-secondary">{t("tasksCard.head.claimed")}</span>
            <SessionChip id={task.claimedBy} state="active" />
            <WriteButton small variant="ghost" onClick={release}>
              {t("tasksCard.head.release")}
            </WriteButton>
          </>
        )}
        {task.waitingForOwner && (
          <>
            {/* The status chip already says "waiting" when that is the status. */}
            {fromGql(task.status) !== "waiting" && (
              <Chip tone="warning" icon="user-hourglass">
                {t("tasksCard.head.waiting")}
              </Chip>
            )}
            <span className="ml-auto">
              <WriteButton variant="primary" onClick={answer}>
                {t("tasksCard.head.answer")}
              </WriteButton>
            </span>
          </>
        )}
      </div>
      {line && (
        <div className="flex items-center gap-2">
          <InlineStatus tone={line.tone}>{line.text}</InlineStatus>
          {line.again && (
            <Button small variant="ghost" onClick={line.again}>
              {t("tasksCard.conflict.setAgain")}
            </Button>
          )}
        </div>
      )}
      {task.isBlocked && task.blockedReason.length > 0 && (
        <Banner tone="warning">
          <p>{t("tasksCard.head.blocked", { code })}</p>
          {task.blockedReason.map((r, i) => (
            <p key={i}>{withLinks(r)}</p>
          ))}
        </Banner>
      )}
      <AnswerDialog target={answering} onClose={() => setAnswering(null)} onAnswered={() => setAnswering(null)} />
    </header>
  );
}

import { useEffect, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { commitWrite } from "../../shell/readOnly";
import { t } from "@agentshub/core/i18n/t";
import { formatDateTime } from "@agentshub/core/format/dates";
import { fromGql } from "@agentshub/core/tasks/vocab";
import { Banner } from "../../ui/ui";
import { Dialog } from "../../ui/Dialog";
import { Textarea, Prose } from "../../ui/FieldSlot";
import type { AnswerDialogMutation, AnswerDialogMutation$variables } from "./__generated__/AnswerDialogMutation.graphql";
import type { AnswerDialogTaskQuery } from "./__generated__/AnswerDialogTaskQuery.graphql";

export interface BlockedTask {
  code: string;
  title: string | null;
}

/** The task, the revision it was read at and the card's texts. */
export interface AnswerTarget {
  id: string;
  code: string;
  title: string;
  revision: number;
  question: string | null;
  contextNote: string | null;
  blocks: BlockedTask[];
}

type Outcome = AnswerDialogMutation$variables["outcome"];

const mutation = graphql`
  mutation AnswerDialogMutation($id: ID!, $revision: Long!, $note: String!, $outcome: AnswerOutcome!) {
    answerWaiting(id: $id, revision: $revision, note: $note, outcome: $outcome) {
      id
      status
      labels
      waitingForOwner
      revision
    }
  }
`;

const taskQuery = graphql`
  query AnswerDialogTaskQuery($id: ID!) {
    node(id: $id) {
      ... on Task {
        id
        title
        status
        labels
        waitingForOwner
        revision
        stats {
          lastChange {
            at
            agent
            session
          }
        }
      }
    }
  }
`;

interface GqlError {
  message?: string;
  extensions?: { code?: unknown };
}

class WriteError extends Error {
  constructor(readonly errors: GqlError[]) {
    super(errors[0]?.message ?? "graphql: write failed");
  }
}
const errorsOf = (e: unknown): GqlError[] => (e instanceof WriteError ? e.errors : (((e as { source?: { errors?: unknown } })?.source?.errors as GqlError[] | undefined) ?? []));

interface Changed {
  status: string;
  stillWaiting: boolean;
  by: string;
  at: string;
  revision: number;
}

/** Left to right after Cancel; the last is the primary. */
const outcomes: { outcome: Outcome; key: "open" | "done" | "drop" }[] = [
  { outcome: "DROP", key: "drop" },
  { outcome: "OPEN", key: "open" },
  { outcome: "DONE", key: "done" },
];

/** A `CONFLICT` keeps the note and says what changed; an answer is never resent by itself. The revision is the one
 * the dialog opened with. */
export function AnswerDialog({ target, onClose, onAnswered }: { target: AnswerTarget | null; onClose: () => void; onAnswered: () => void }) {
  const env = useRelayEnvironment();
  const [note, setNote] = useState("");
  const [tried, setTried] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [changed, setChanged] = useState<Changed | "unread" | null>(null);
  const [revision, setRevision] = useState(0);
  const open = useRef<string | null>(null);

  useEffect(() => {
    open.current = target?.id ?? null;
    setNote("");
    setTried(false);
    setBusy(false);
    setError(null);
    setChanged(null);
    setRevision(target?.revision ?? 0);
  }, [target?.id]);

  const send = (outcome: Outcome) => {
    if (!target || busy) return;
    const text = note.trim();
    if (!text) {
      setTried(true);
      return;
    }
    setBusy(true);
    setError(null);
    const id = target.id;
    const sent = revision;
    new Promise<void>((resolve, reject) =>
      commitWrite<AnswerDialogMutation>(env, {
        mutation,
        variables: { id, revision: sent, note: text, outcome },
        onCompleted: (_r, errors) => (errors?.length ? reject(new WriteError(errors as GqlError[])) : resolve()),
        onError: reject,
      }),
    ).then(
      () => {
        if (open.current !== id) return;
        setBusy(false);
        onAnswered();
      },
      async (e: unknown) => {
        if (open.current !== id) return;
        if (!errorsOf(e).some((x) => x.extensions?.code === "CONFLICT")) {
          setBusy(false);
          setError(errorsOf(e)[0]?.message ?? (e instanceof Error ? e.message : String(e)));
          return;
        }
        try {
          const d = await fetchQuery<AnswerDialogTaskQuery>(env, taskQuery, { id }, { fetchPolicy: "network-only" }).toPromise();
          const n = d?.node;
          if (open.current !== id) return;
          if (n?.revision === undefined || !n.status || !n.stats) setChanged("unread");
          else {
            setRevision(n.revision);
            const last = n.stats.lastChange;
            setChanged({ status: n.status, stillWaiting: !!n.waitingForOwner, by: last.agent ?? last.session ?? t("tasksWaiting.askedByUnknown"), at: last.at, revision: n.revision });
          }
        } catch {
          if (open.current === id) setChanged("unread");
        }
        if (open.current === id) setBusy(false);
      },
    );
  };

  const gone = changed !== null && changed !== "unread" && !changed.stillWaiting;
  const more = outcomes.slice(0, -1);
  const last = outcomes[outcomes.length - 1]!;
  const notice =
    changed === null || !target
      ? null
      : changed === "unread"
        ? t("tasksWaiting.answer.conflictUnread", { code: target.code })
        : `${t("tasksWaiting.answer.conflict", { code: target.code, status: t(`uiList.status.${fromGql(changed.status)}`), who: changed.by, at: formatDateTime(new Date(changed.at)) })} ${t(changed.stillWaiting ? "tasksWaiting.answer.conflictStill" : "tasksWaiting.answer.conflictGone", { code: target.code })}`;

  return (
    <Dialog
      title={target ? t("tasksWaiting.answer.title", { code: target.code }) : t("tasksWaiting.title")}
      open={target !== null}
      onClose={onClose}
      primary={{ label: t(`tasksWaiting.answer.${last.key}`), tip: t(`tasksWaiting.answer.${last.key}Tip`), onPress: () => send(last.outcome), disabled: busy || gone }}
      cancelTip={t("tasksWaiting.answer.cancelTip")}
      row={more.map((o) => ({ label: t(`tasksWaiting.answer.${o.key}`), tip: t(`tasksWaiting.answer.${o.key}Tip`), disabled: busy || gone, onPress: () => send(o.outcome) }))}
    >
      {target && (
        <div className="flex flex-col gap-3">
          <h4>{target.title}</h4>
          <section aria-label={t("tasksWaiting.detail.question")}>
            <h4>{t("tasksWaiting.detail.question")}</h4>
            {target.question ? <Prose text={target.question} /> : <p className="text-text-secondary">{t("tasksWaiting.detail.noQuestion")}</p>}
          </section>
          {target.contextNote && (
            <section aria-label={t("tasksWaiting.detail.context")}>
              <h4>{t("tasksWaiting.detail.context")}</h4>
              <Prose text={target.contextNote} />
            </section>
          )}
          <section aria-label={t("tasksWaiting.detail.blocks")}>
            <h4>{t("tasksWaiting.detail.blocks")}</h4>
            {target.blocks.length === 0 ? (
              <p className="text-text-secondary">{t("tasksWaiting.detail.blocksNone")}</p>
            ) : (
              <ul>
                {target.blocks.map((b) => (
                  <li key={b.code}>
                    <span className="ah-mono">{b.code}</span> {b.title}
                  </li>
                ))}
              </ul>
            )}
          </section>
          {notice && <Banner tone="warning">{notice}</Banner>}
          {error && <Banner tone="error">{t("tasksWaiting.answer.failed", { reason: error })}</Banner>}
          <Textarea
            label={t("tasksWaiting.answer.note")}
            value={note}
            autoFocus
            invalid={tried && !note.trim()}
            hint={tried && !note.trim() ? t("tasksWaiting.answer.noteRequired") : t("tasksWaiting.answer.noteHint")}
            onChange={(e) => setNote(e.target.value)}
          />
        </div>
      )}
    </Dialog>
  );
}

import { WriteButton, WriteTextarea } from "../../shell/WriteButton";
import { useEffect, useRef, useState, type MutableRefObject } from "react";
import { graphql, usePaginationFragment, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import type { SaveConflict } from "@agentshub/core/session/saves";
import { saves } from "../../state";
import { Button } from "../../ui/Button";
import { Note, type ProvenanceProps } from "../../ui/Note";
import { InlineStatus } from "../../ui/ui";
import { pinTab } from "../tabs";
import type { NotesThread_task$key } from "./__generated__/NotesThread_task.graphql";
import type { NotesThreadAddMutation } from "./__generated__/NotesThreadAddMutation.graphql";
import { fieldEdits } from "./fieldEdits";
import { commit, isConflict, provenanceOf, readTask, reasonOf } from "./writes";

export const notesPage = 50;

const fragment = graphql`
  fragment NotesThread_task on Task @refetchable(queryName: "NotesThreadPaginationQuery") @argumentDefinitions(count: { type: "Int", defaultValue: 50 }, cursor: { type: "String" }) {
    id
    revision
    displayId
    notes(first: $count, after: $cursor) @connection(key: "NotesThread_notes") {
      totalCount
      edges {
        node {
          noteId
          text
          createdAt
          by
        }
      }
    }
  }
`;

const addMutation = graphql`
  mutation NotesThreadAddMutation($id: ID!, $revision: Long!, $text: String!, $key: String!) {
    addTaskNote(id: $id, revision: $revision, text: $text, key: $key) {
      id
      revision
      updatedAt
    }
  }
`;

/** `source:rest` ("site:355a1b2c-...") or a bare UUID. */
const sessionId = /^(?:[a-z][\w-]*:.+|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/i;

/** The hub serves one string, the writing session or else the agent; a "site:" session is the user's. */
export function noteAuthor(by: string | null | undefined, at: string): ProvenanceProps {
  if (!by || !sessionId.test(by)) return provenanceOf({ at, agent: by });
  const owner = by.startsWith("site:");
  return { ...provenanceOf({ at, agent: owner ? "owner" : t("tasksCard.notes.agent") }), session: by };
}
/** A note the queue could not add comes back into the composer. */
const noteField = "note";

/** The composer saves through the queue (D120) with a key kept for a resend, so a resent press never adds twice. */
export function NotesThread({ task, focusRef, onAdded, readOnly }: { task: NotesThread_task$key; focusRef?: MutableRefObject<(() => void) | null>; onAdded: () => void; readOnly?: boolean }) {
  const env = useRelayEnvironment();
  const { data, hasNext, loadNext, isLoadingNext } = usePaginationFragment(fragment, task);
  const [text, setText] = useState("");
  const [status, setStatus] = useState<{ tone: "warning" | "error" | "neutral"; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const key = useRef(crypto.randomUUID());
  const box = useRef<HTMLDivElement>(null);
  const latest = useRef({ id: data.id, revision: data.revision, onAdded });
  latest.current = { id: data.id, revision: data.revision, onAdded };

  useEffect(() => {
    if (focusRef) focusRef.current = () => box.current?.querySelector("textarea")?.focus();
  });
  useEffect(
    () =>
      fieldEdits.on(data.id, noteField, (r) => {
        pinTab(data.displayId); // The note comes back: a preview tab may no longer be replaced.
        setText(r.mine ?? "");
        setStatus({ tone: "warning", text: t("tasksCard.notes.reopened") });
      }),
    [data.id],
  );

  const notes = data.notes.edges.map((e) => e.node);
  const left = data.notes.totalCount - notes.length;

  const add = async () => {
    const body = text;
    if (body.trim() === "" || busy) return;
    const taskId = latest.current.id;
    const k = key.current;
    // A note never conflicts with a field: a stale revision goes again unasked.
    const attempt = async (revision: number): Promise<void | SaveConflict> => {
      try {
        await commit<NotesThreadAddMutation>(env, addMutation, { id: taskId, revision, text: body, key: k });
        latest.current.onAdded();
        return;
      } catch (e) {
        if (!isConflict(e)) throw e;
      }
      const now = await readTask(env, taskId);
      return {
        outcome: "resend",
        resend: () => attempt(now.revision),
        reopen: () => fieldEdits.reopen(taskId, noteField, { mine: body, theirs: null, by: provenanceOf(now.stats.lastChange) }),
      };
    };
    setBusy(true);
    setStatus(null);
    try {
      const r = await saves.save({ label: t("tasksCard.notes.label", { code: data.displayId }), send: () => attempt(latest.current.revision) });
      if (r === "sent" || r === "waiting") {
        setText("");
        key.current = crypto.randomUUID();
        if (r === "waiting") setStatus({ tone: "warning", text: t("tasksCard.notes.waiting") });
      }
    } catch (e) {
      setStatus({ tone: "error", text: t("tasksCard.notes.failed", { reason: reasonOf(e) }) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="ah-slot" aria-label={t("tasksCard.notes.title")}>
      <div className="ah-slot__head">
        <h4 className="ah-slot__title">{t("tasksCard.notes.title")}</h4>
        <span className="ah-slot__note">{t("tasksCard.notes.count", { shown: notes.length, total: data.notes.totalCount })}</span>
        <span className="ah-slot__rule" />
      </div>
      {notes.length === 0 && <p className="ah-secondary">{t("tasksCard.notes.none")}</p>}
      {notes.map((n) => (
        <Note key={n.noteId} text={n.text} by={noteAuthor(n.by, n.createdAt)} />
      ))}
      {hasNext && (
        <Button small variant="ghost" disabled={isLoadingNext} onClick={() => loadNext(notesPage)}>
          {t("tasksCard.notes.more", { n: left })}
        </Button>
      )}
      {!readOnly && (
        <div
          ref={box}
          className="flex flex-col gap-2"
          onKeyDown={(e) => {
            if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) {
              e.preventDefault();
              e.stopPropagation();
              void add();
            }
          }}
        >
          <WriteTextarea
            label={t("tasksCard.notes.new")}
            rows={3}
            value={text}
            onChange={(e) => {
              // Typing pins the tab: a replaced preview tab would drop the text.
              if (e.target.value !== "") pinTab(data.displayId);
              setText(e.target.value);
            }}
          />
          <div className="flex items-center gap-2">
            <WriteButton small variant="primary" kbd={t("tasksCard.edit.saveKey")} disabled={busy || text.trim() === ""} onClick={() => void add()}>
              {t("tasksCard.notes.add")}
            </WriteButton>
            {status && <InlineStatus tone={status.tone}>{status.text}</InlineStatus>}
          </div>
        </div>
      )}
    </section>
  );
}

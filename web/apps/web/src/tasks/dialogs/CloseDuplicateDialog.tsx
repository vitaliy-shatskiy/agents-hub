import { useEffect, useId, useRef, useState } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { t } from "@agentshub/core/i18n/t";
import { defaultFilter, toFilterInput } from "@agentshub/core/tasks/filter";
import { toast } from "../../shell/toasts";
import { MenuBody } from "../../ui/ContextMenu";
import { Dialog } from "../../ui/Dialog";
import { InlineStatus } from "../../ui/ui";
import type { CloseDuplicateDialogMutation } from "./__generated__/CloseDuplicateDialogMutation.graphql";
import type { CloseDuplicateDialogSearchQuery } from "./__generated__/CloseDuplicateDialogSearchQuery.graphql";
import { codeIs, commit, reasonOf } from "../BulkBar";
import type { TaskRow } from "../TaskList";

const searchQuery = graphql`
  query CloseDuplicateDialogSearchQuery($filter: TaskFilterInput!) {
    tasks(filter: $filter, first: 20) {
      edges {
        node {
          id
          displayId
          title
        }
      }
    }
  }
`;

const closeMutation = graphql`
  mutation CloseDuplicateDialogMutation($id: ID!, $revision: Long!, $original: String!) {
    closeAsDuplicate(id: $id, revision: $revision, original: $original) {
      id
      status
      storedStatus
      isBlocked
      revision
      updatedAt
    }
  }
`;

export const searchDelayMs = 200;

export interface CloseDuplicateDialogProps {
  task: TaskRow | null;
  onClose: () => void;
  refresh: (ids: string[]) => Promise<unknown>;
  onDone: () => void;
}

interface Candidate {
  id: string;
  code: string;
  title: string;
}

/** A stale revision changes nothing: the task is read again and the dialog stays for another try. */
export function CloseDuplicateDialog({ task, onClose, refresh, onDone }: CloseDuplicateDialogProps) {
  const env = useRelayEnvironment();
  const [text, setText] = useState("");
  const [found, setFound] = useState<Candidate[]>([]);
  const [chosen, setChosen] = useState<string | null>(null);
  const [note, setNote] = useState<{ tone: "warning" | "error"; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const id = useId();
  const code = task?.code;
  const project = task?.project.key;
  const taskId = task?.id;
  const latest = useRef(0);

  useEffect(() => {
    if (code) {
      setText("");
      setChosen(null);
      setNote(null);
    }
  }, [code]);

  useEffect(() => {
    if (!code || !project) return;
    const mine = ++latest.current;
    const timer = setTimeout(() => {
      const filter = toFilterInput({ ...defaultFilter(project), statuses: null, text: text.trim() });
      fetchQuery<CloseDuplicateDialogSearchQuery>(env, searchQuery, { filter }, { fetchPolicy: "network-only" })
        .toPromise()
        .then(
          (d) => {
            if (mine !== latest.current) return;
            setFound((d?.tasks.edges ?? []).map((e) => ({ id: e.node.id, code: e.node.displayId, title: e.node.title })).filter((c) => c.code !== code));
          },
          (e: unknown) => mine === latest.current && setNote({ tone: "error", text: t("tasksList.dup.failed", { reason: reasonOf(e) }) }),
        );
    }, searchDelayMs);
    return () => clearTimeout(timer);
  }, [env, code, project, text]);

  const press = async () => {
    if (!task || !chosen || busy) return;
    setBusy(true);
    setNote(null);
    try {
      await commit<CloseDuplicateDialogMutation>(env, closeMutation, { id: task.id, revision: task.revision, original: chosen });
      toast({ tone: "success", title: t("tasksList.dup.doneTitle"), text: t("tasksList.dup.done", { code: task.code, original: chosen }) });
      onDone();
    } catch (e) {
      if (codeIs(e, "CONFLICT")) {
        setNote({ tone: "warning", text: t("tasksList.dup.stale", { code: task.code }) });
        if (taskId) await refresh([taskId]);
      } else setNote({ tone: "error", text: t("tasksList.dup.failed", { reason: reasonOf(e) }) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog title={t("tasksList.dup.title")} open={task !== null} onClose={onClose} primary={task ? { label: t("tasksList.dup.confirm"), onPress: () => void press(), disabled: chosen === null || busy } : undefined}>
      {task && (
        <>
          <p>{t("tasksList.dup.intro", { code: task.code })}</p>
          <label htmlFor={id}>{t("tasksList.dup.search")}</label>
          <div className="ah-input">
            <input id={id} className="ah-input__el" value={text} autoFocus onChange={(e) => setText(e.target.value)} />
          </div>
          {found.length === 0 ? (
            <p className="text-text-secondary">{t("tasksList.dup.none")}</p>
          ) : (
            <MenuBody items={found.map((c) => ({ id: c.code, label: `${c.code} ${c.title}`, checked: c.code === chosen }))} label={t("tasksList.dup.results")} mode="radio" autoFocus={false} onPick={(entry) => setChosen(entry.id)} />
          )}
          {note && <InlineStatus tone={note.tone}>{note.text}</InlineStatus>}
        </>
      )}
    </Dialog>
  );
}

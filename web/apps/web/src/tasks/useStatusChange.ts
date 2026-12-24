import { useMemo } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { commitWrite } from "../shell/readOnly";
import type { GraphQLTaggedNode, IEnvironment } from "relay-runtime";
import { t } from "@agentshub/core/i18n/t";
import { fieldConflict } from "@agentshub/core/tasks/conflict";
import { canMove, canMoveAll, type Movable } from "@agentshub/core/tasks/moves";
import { fromGql, toGql, type DisplayStatus, type StoredStatus } from "@agentshub/core/tasks/vocab";
import { store } from "../state";
import { toast } from "../shell/toasts";
import type { useStatusChangeSetManyMutation } from "./__generated__/useStatusChangeSetManyMutation.graphql";
import type { useStatusChangeSetMutation } from "./__generated__/useStatusChangeSetMutation.graphql";
import type { useStatusChangeTaskQuery } from "./__generated__/useStatusChangeTaskQuery.graphql";

export type StatusTask = Movable & { id: string; revision: number; code: string };

export type StatusAsk = { kind: "start"; codes: string[]; answer: (ok: boolean) => void } | { kind: "defer"; codes: string[]; answer: (until: string | null) => void };

export const statusAsk = store<StatusAsk | null>(null);

/** A question still open is answered "cancel" first. */
function ask<T>(make: (answer: (v: T) => void) => StatusAsk): Promise<T> {
  const open = statusAsk.get();
  if (open?.kind === "start") open.answer(false);
  else if (open?.kind === "defer") open.answer(null);
  return new Promise<T>((resolve) => {
    const item = make((v) => {
      if (statusAsk.get() === item) statusAsk.set(null);
      resolve(v);
    });
    statusAsk.set(item);
  });
}

const askStart = (codes: string[]) => ask<boolean>((answer) => ({ kind: "start", codes, answer }));
const askDefer = (codes: string[]) => ask<string | null>((answer) => ({ kind: "defer", codes, answer }));

const setMutation = graphql`
  mutation useStatusChangeSetMutation($id: ID!, $revision: Long!, $status: TaskStatus!, $deferUntil: DateTime) {
    setTaskStatus(id: $id, revision: $revision, status: $status, deferUntil: $deferUntil) {
      id
      status
      storedStatus
      isBlocked
      revision
      updatedAt
      deferUntil
    }
  }
`;

const setManyMutation = graphql`
  mutation useStatusChangeSetManyMutation($tasks: [TaskAtInput!]!, $status: TaskStatus!) {
    setTasksStatus(tasks: $tasks, status: $status) {
      id
      status
      storedStatus
      isBlocked
      revision
      updatedAt
    }
  }
`;

const taskQuery = graphql`
  query useStatusChangeTaskQuery($id: ID!) {
    node(id: $id) {
      ... on Task {
        id
        status
        storedStatus
        isBlocked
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
  extensions?: { code?: unknown; stale?: { id?: unknown; displayId?: unknown }[] };
}

class WriteError extends Error {
  constructor(readonly errors: GqlError[]) {
    super(errors[0]?.message ?? "graphql: write failed");
  }
}

const errorsOf = (e: unknown): GqlError[] => (e instanceof WriteError ? e.errors : (((e as { source?: { errors?: unknown } })?.source?.errors as GqlError[] | undefined) ?? []));
const codeIs = (e: unknown, code: string) => errorsOf(e).some((x) => x.extensions?.code === code);

function commit<T extends useStatusChangeSetMutation | useStatusChangeSetManyMutation>(env: IEnvironment, mutation: GraphQLTaggedNode, variables: T["variables"]): Promise<T["response"]> {
  return new Promise((resolve, reject) => {
    commitWrite<T>(env, {
      mutation,
      variables,
      onCompleted: (r, errors) => (errors?.length ? reject(new WriteError(errors as GqlError[])) : resolve(r)),
      onError: reject,
    });
  });
}

/** The hub's REFUSED is "refused"; anything else (no answer, an error) is "failed". */
function notTaken(e: unknown): "refused" | "failed" {
  toast({ tone: "error", title: t("tasksFrame.status.failedTitle"), text: t("tasksFrame.status.failed", { reason: errorsOf(e)[0]?.message ?? (e instanceof Error ? e.message : String(e)) }) });
  return codeIs(e, "REFUSED") ? "refused" : "failed";
}

export interface StatusConflict {
  conflict: true;
  theirs: DisplayStatus;
  by: { agent: string | null; session: string | null; at: string };
}

export type StatusResult = "done" | "refused" | "cancelled" | "failed" | StatusConflict;

export interface StatusChange {
  /** `refused` by the move rules (nothing sent) or by the hub. A `StatusConflict` means someone else changed it:
   * nothing is overwritten. */
  change: (task: StatusTask, to: DisplayStatus) => Promise<StatusResult>;
  /** One revision-checked write. Tasks the move rules refuse come back in `refused`; BLOCKED and DEFERRED are
   * refused in bulk. A CONFLICT names the stale tasks and writes nothing. */
  changeMany: (tasks: StatusTask[], to: DisplayStatus) => Promise<{ changed: number; refused: string[]; stale: string[]; failed: boolean }>;
}

type Fresh = Movable & { revision: number; by: StatusConflict["by"] };

/** Nothing is optimistic: the rows change when the hub answers. */
export function useStatusChange(): StatusChange {
  const env = useRelayEnvironment();
  return useMemo<StatusChange>(() => {
    const send = (id: string, revision: number, to: DisplayStatus, deferUntil: string | null) => commit<useStatusChangeSetMutation>(env, setMutation, { id, revision, status: toGql(to) as never, deferUntil });

    const fresh = async (id: string): Promise<Fresh | null> => {
      const d = await fetchQuery<useStatusChangeTaskQuery>(env, taskQuery, { id }, { fetchPolicy: "network-only" }).toPromise();
      const n = d?.node;
      if (!n || n.revision === undefined || !n.status || !n.storedStatus || !n.stats) return null;
      const last = n.stats.lastChange;
      return {
        status: fromGql(n.status),
        stored: fromGql(n.storedStatus) as StoredStatus,
        isBlocked: !!n.isBlocked,
        revision: n.revision,
        by: { agent: last.agent ?? null, session: last.session ?? null, at: last.at },
      };
    };
    const conflictWith = (now: Fresh): StatusConflict => ({ conflict: true, theirs: now.stored, by: now.by });

    return {
      async change(task, to) {
        const check = canMove(task, to);
        if (check.ok === false) return "refused";
        let deferUntil: string | null = null;
        if (check.ok === "confirm" && !(await askStart([task.code]))) return "cancelled";
        if (check.ok === "date") {
          deferUntil = await askDefer([task.code]);
          if (deferUntil === null) return "cancelled";
        }
        try {
          await send(task.id, task.revision, to, deferUntil);
          return "done";
        } catch (e) {
          if (!codeIs(e, "CONFLICT")) return notTaken(e);
        }
        try {
          const now = await fresh(task.id);
          if (!now) return "failed";
          const outcome = fieldConflict(task.stored, to, now.stored);
          if (outcome === "nothing") return "done";
          if (outcome === "conflict") return conflictWith(now);
          const again = canMove(now, to);
          if (again.ok === false) return "refused";
          // A confirmation the user did not give for this state does not count.
          if (again.ok === "confirm" && check.ok !== "confirm") return conflictWith(now);
          try {
            await send(task.id, now.revision, to, deferUntil);
            return "done";
          } catch (e) {
            if (!codeIs(e, "CONFLICT")) return notTaken(e);
            const later = await fresh(task.id);
            return later ? conflictWith(later) : "failed";
          }
        } catch (e) {
          return notTaken(e) === "refused" ? "refused" : "failed";
        }
      },

      async changeMany(tasks, to) {
        if (to === "blocked" || to === "deferred") return { changed: 0, refused: tasks.map((x) => x.code), stale: [], failed: false };
        const { ok, refused } = canMoveAll(tasks, to);
        const refusedCodes = refused.filter((r) => !(r.check.ok === false && r.check.reason === "same")).map((r) => r.task.code);
        const nothing = { changed: 0, refused: refusedCodes, stale: [], failed: false };
        const starting = ok.filter((x) => canMove(x, to).ok === "confirm");
        if (starting.length > 0 && !(await askStart(starting.map((x) => x.code)))) return nothing;
        if (ok.length === 0) return nothing;
        try {
          const r = await commit<useStatusChangeSetManyMutation>(env, setManyMutation, {
            tasks: ok.map((x) => ({ id: x.id, revision: x.revision })),
            status: toGql(to) as never,
          });
          return { ...nothing, changed: r.setTasksStatus.length };
        } catch (e) {
          const conflict = errorsOf(e).find((x) => x.extensions?.code === "CONFLICT");
          if (!conflict) return { ...nothing, failed: notTaken(e) === "failed", refused: codeIs(e, "REFUSED") ? [...refusedCodes, ...ok.map((x) => x.code)] : refusedCodes };
          const stale = (conflict.extensions?.stale ?? []).map((s) => (typeof s.displayId === "string" ? s.displayId : (ok.find((x) => x.id === String(s.id))?.code ?? String(s.id))));
          return { ...nothing, stale };
        }
      },
    };
  }, [env]);
}

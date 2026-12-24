import { fetchQuery, graphql } from "react-relay";
import type { IEnvironment } from "relay-runtime";
import { commitWrite } from "../shell/readOnly";
import type { UndoDirection } from "./undoKeys";
import type { useUndoApplyMutation } from "./__generated__/useUndoApplyMutation.graphql";
import type { useUndoPreviewQuery, useUndoPreviewQuery$data } from "./__generated__/useUndoPreviewQuery.graphql";

const previewQuery = graphql`
  query useUndoPreviewQuery($direction: UndoDirection!, $steps: Int!) {
    undoPreview(direction: $direction, steps: $steps) {
      more
      capReached
      steps {
        writeId
        at
        tasks {
          taskId
          displayId
          revision
        }
        changes {
          entity
          entityId
          taskDisplayId
          kind
          field
          text
          owner
          current
          result
          conflict
          confirmable
          reason
          currentBy {
            at
            agent
            session
          }
        }
      }
    }
  }
`;

const applyMutation = graphql`
  mutation useUndoApplyMutation($direction: UndoDirection!, $steps: [UndoStepInput!]!, $key: String!) {
    applyUndo(direction: $direction, steps: $steps, key: $key) {
      reverted
      kept
      tasks {
        id
        title
        status
        storedStatus
        isBlocked
        priority
        size
        hours
        description
        design
        acceptance
        deferUntil
        dueAt
        claimedBy
        closedAt
        closedReason
        labels
        revision
        updatedAt
      }
    }
  }
`;

export type UndoPreview = useUndoPreviewQuery$data["undoPreview"];
export type UndoStep = UndoPreview["steps"][number];
export type UndoLine = UndoStep["changes"][number];

export const lineKey = (l: Pick<UndoLine, "entity" | "entityId" | "field">) => `${l.entity}:${l.entityId}:${l.field}`;

const gql = (d: UndoDirection) => (d === "undo" ? "UNDO" : "REDO");

/** Read anew from the hub every time: there is no client stack. */
export async function readPreview(env: IEnvironment, direction: UndoDirection, steps: number): Promise<UndoPreview> {
  const d = await fetchQuery<useUndoPreviewQuery>(env, previewQuery, { direction: gql(direction), steps }, { fetchPolicy: "network-only" }).toPromise();
  if (!d) throw new Error("the hub sent no preview");
  return d.undoPreview;
}

interface GqlError {
  message?: string;
  extensions?: { code?: unknown; reason?: unknown; stale?: unknown };
}

/** The undo's own CONFLICT is read here and never reaches the field conflict handlers. */
export type ApplyFailure = { kind: "stackChanged" } | { kind: "stale" } | { kind: "failed"; reason: string };

export function failureOf(errors: readonly GqlError[] | undefined, e?: unknown): ApplyFailure {
  const first = errors?.[0];
  if (first?.extensions?.code === "CONFLICT" && first.extensions.reason === "UNDO_STACK_CHANGED") return { kind: "stackChanged" };
  if (first?.extensions?.code === "CONFLICT") return { kind: "stale" };
  return { kind: "failed", reason: first?.message ?? (e instanceof Error ? e.message : String(e ?? "")) };
}

let keys = 0;

/** One key per press, so a resent request writes once. */
export function applyUndo(env: IEnvironment, direction: UndoDirection, steps: readonly UndoStep[], confirmed: ReadonlySet<string>) {
  const key = `${Date.now().toString(36)}-${++keys}`;
  return new Promise<{ reverted: number; kept: number }>((resolve, reject) => {
    commitWrite<useUndoApplyMutation>(env, {
      mutation: applyMutation,
      variables: {
        direction: gql(direction),
        key,
        steps: steps.map((s) => ({
          writeId: s.writeId,
          tasks: s.tasks.map((t) => ({ id: t.taskId, revision: t.revision })),
          confirmed: s.changes.filter((c) => c.conflict && c.confirmable && confirmed.has(lineKey(c))).map((c) => ({ entity: c.entity, entityId: c.entityId, field: c.field })),
        })),
      },
      onCompleted: (r, errors) => (errors?.length ? reject(failureOf(errors)) : resolve(r.applyUndo)),
      onError: (e) => reject(failureOf((e as { source?: { errors?: GqlError[] } })?.source?.errors ?? undefined, e)),
    });
  });
}

import { fetchQuery, graphql } from "react-relay";
import { commitWrite } from "../../shell/readOnly";
import type { GraphQLTaggedNode, IEnvironment, MutationParameters } from "relay-runtime";
import { formatDateTime } from "@agentshub/core/format/dates";
import type { ProvenanceProps } from "../../ui/Note";
import type { writesTaskQuery, writesTaskQuery$data } from "./__generated__/writesTaskQuery.graphql";

interface GqlError {
  message?: string;
  extensions?: { code?: unknown };
}

export class WriteError extends Error {
  constructor(readonly errors: GqlError[]) {
    super(errors[0]?.message ?? "graphql: write failed");
  }
}

const errorsOf = (e: unknown): GqlError[] => (e instanceof WriteError ? e.errors : (((e as { source?: { errors?: unknown } })?.source?.errors as GqlError[] | undefined) ?? []));

/** The task changed since the revision the write named (D104). */
export const isConflict = (e: unknown) => errorsOf(e).some((x) => x.extensions?.code === "CONFLICT");

export const reasonOf = (e: unknown) => errorsOf(e)[0]?.message ?? (e instanceof Error ? e.message : String(e));

/** Rejects with the transport error (a 401 `HttpError` stays one, so the save queue can hold) or with a
 * `WriteError`. */
export function commit<T extends MutationParameters>(env: IEnvironment, mutation: GraphQLTaggedNode, variables: T["variables"]): Promise<T["response"]> {
  return new Promise((resolve, reject) => {
    commitWrite<T>(env, {
      mutation,
      variables,
      onCompleted: (r, errors) => (errors?.length ? reject(new WriteError(errors as GqlError[])) : resolve(r)),
      onError: reject,
    });
  });
}

const taskQuery = graphql`
  query writesTaskQuery($id: ID!) {
    node(id: $id) {
      ... on Task {
        id
        revision
        title
        description
        design
        acceptance
        deferUntil
        dueAt
        priority
        stats {
          lastChange {
            at
            agent
            session
            account
            model
          }
        }
      }
    }
  }
`;

type TaskNode = NonNullable<writesTaskQuery$data["node"]>;
export type FreshTask = TaskNode & { revision: number; stats: NonNullable<TaskNode["stats"]> };

export async function readTask(env: IEnvironment, id: string): Promise<FreshTask> {
  const d = await fetchQuery<writesTaskQuery>(env, taskQuery, { id }, { fetchPolicy: "network-only" }).toPromise();
  const n = d?.node;
  if (!n || n.revision === undefined || !n.stats) throw new Error(`task ${id} is gone`);
  return n as FreshTask;
}

/** The user when the agent is "owner" or unknown. */
export function provenanceOf(p: { at: string; agent?: string | null; session?: string | null; account?: string | null; model?: string | null }): ProvenanceProps {
  const agent = p.agent ?? null;
  const owner = agent === null || agent === "owner";
  return {
    who: agent ?? "owner",
    kind: owner ? "owner" : "agent",
    session: p.session ?? null,
    account: p.account ?? null,
    model: p.model ?? null,
    at: formatDateTime(new Date(p.at)),
  };
}

/** Label, note and link writes do not bump the revision, so a stale one goes once more with the fresh revision,
 * unasked; a second CONFLICT reaches the caller. */
export async function withFreshRevision<T>(env: IEnvironment, id: string, revision: number, write: (revision: number) => Promise<T>): Promise<T> {
  try {
    return await write(revision);
  } catch (e) {
    if (!isConflict(e)) throw e;
  }
  const now = await readTask(env, id);
  return write(now.revision);
}

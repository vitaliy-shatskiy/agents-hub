import { useMemo } from "react";
import { fetchQuery, graphql, useRelayEnvironment } from "react-relay";
import { commitWrite } from "../shell/readOnly";
import { CeremonyError } from "../auth/passkey";
import type { passkeysApiListQuery } from "./__generated__/passkeysApiListQuery.graphql";
import type { passkeysApiRemoveMutation } from "./__generated__/passkeysApiRemoveMutation.graphql";

export interface PasskeyRow {
  id: string;
  /** base64url: the subject of the removal's step-up. */
  credentialId: string;
  name: string | null;
  hostname: string;
  createdAt: string;
  lastUsedAt: string | null;
  thisSession: boolean;
  removable: boolean;
}

export interface RemovedPasskey {
  name: string | null;
  hostname: string;
  thisSession: boolean;
}

/** The screen passes the Relay implementation, tests a fake. */
export interface PasskeysApi {
  list: () => Promise<{ items: PasskeyRow[]; hostnames: number }>;
  /** STEP_UP_REQUIRED throws `CeremonyError("refused")`. */
  remove: (id: string, grant: string) => Promise<RemovedPasskey>;
}

const listQuery = graphql`
  query passkeysApiListQuery {
    passkeys {
      hostnames
      items {
        id
        credentialId
        name
        hostname
        createdAt
        lastUsedAt
        thisSession
        removable
      }
    }
  }
`;

const removeMutation = graphql`
  mutation passkeysApiRemoveMutation($id: ID!, $grant: String!) {
    removePasskey(id: $id, grant: $grant) {
      name
      hostname
      thisSession
    }
  }
`;

type GqlError = { extensions?: { code?: unknown } };
const stepUpRequired = (errors: unknown) => Array.isArray(errors) && errors.some((e) => (e as GqlError)?.extensions?.code === "STEP_UP_REQUIRED");

/** Relay hands a GraphQL error over as an Error whose `source.errors` holds the response's errors. */
const failure = (e: unknown) => (stepUpRequired((e as { source?: { errors?: unknown } })?.source?.errors) ? new CeremonyError("refused") : e);

export function usePasskeysApi(): PasskeysApi {
  const env = useRelayEnvironment();
  return useMemo<PasskeysApi>(
    () => ({
      list: async () => {
        const d = await fetchQuery<passkeysApiListQuery>(env, listQuery, {}, { fetchPolicy: "network-only" }).toPromise();
        if (!d) throw new Error("passkeys: no data");
        return { items: d.passkeys.items.map((p) => ({ ...p, name: p.name ?? null, lastUsedAt: p.lastUsedAt ?? null })), hostnames: d.passkeys.hostnames };
      },
      remove: (id, grant) =>
        new Promise<RemovedPasskey>((resolve, reject) => {
          commitWrite<passkeysApiRemoveMutation>(env, {
            mutation: removeMutation,
            variables: { id, grant },
            onCompleted: (r, errors) => {
              if (errors?.length) reject(stepUpRequired(errors) ? new CeremonyError("refused") : new Error(errors[0]!.message));
              else resolve({ name: r.removePasskey.name ?? null, hostname: r.removePasskey.hostname, thisSession: r.removePasskey.thisSession });
            },
            onError: (e) => reject(failure(e)),
          });
        }),
    }),
    [env],
  );
}

import { useCallback, useEffect, useState } from "react";
import { fetchQuery, graphql, requestSubscription, useRelayEnvironment } from "react-relay";
import { HttpError, HubUnreachable } from "@agentshub/core/relay/environment";
import { reachable, session, useStore } from "../state";
import type { ShellDataQuery, ShellDataQuery$data } from "./__generated__/ShellDataQuery.graphql";
import type { ShellDataStatusQuery } from "./__generated__/ShellDataStatusQuery.graphql";
import type { ShellDataChangesSubscription } from "./__generated__/ShellDataChangesSubscription.graphql";
import type { ShellDataHeadQuery } from "./__generated__/ShellDataHeadQuery.graphql";
import { followChanges } from "./changes";
import { statusEveryMs } from "./statusEvery";

export type HubStatus = ShellDataQuery$data["hubStatus"];
export type ProjectPage = ShellDataQuery$data["projects"];

export const projectCap = 50;

const shellQuery = graphql`
  query ShellDataQuery {
    viewer {
      name
      readOnlyUntil
      agent
      agentSession
      linkMadeAt
      linkMadeBy
    }
    hubStatus {
      version
      backup {
        lastVerifiedAt
        ok
        error
      }
      queue {
        waiting
        rejected
      }
      workers {
        name
        awake
      }
      eco {
        until
        since
      }
    }
    agentUsageEnabled
    projects(first: 50) {
      edges {
        node {
          id
          key
          name
        }
      }
      pageInfo {
        hasNextPage
      }
    }
  }
`;

const statusQuery = graphql`
  query ShellDataStatusQuery {
    hubStatus {
      version
      backup {
        lastVerifiedAt
        ok
        error
      }
      queue {
        waiting
        rejected
      }
      workers {
        name
        awake
      }
      eco {
        until
        since
      }
    }
  }
`;

const headQuery = graphql`
  query ShellDataHeadQuery {
    hubStatus {
      lastSeq
    }
  }
`;

const changesSubscription = graphql`
  subscription ShellDataChangesSubscription($afterSeq: Long!) {
    changes(afterSeq: $afterSeq) {
      seq
      truncated
      entity
      entityId
      op
      at
      agent
      session
    }
  }
`;

/** Only a request the hub never answered raises the banner. A refusal is an answer: after a socket drop the banner
 * would else hide the signed-out one for good, as the socket does not dial while the session is expired. */
const lost = (e: unknown) => {
  if (e instanceof HubUnreachable) reachable.set(false);
  else if (e instanceof HttpError) reachable.set(true);
};

const noStatus = new Error("hubStatus: no data");

/** Only a refusal (401, 403) ends the feed; after a 5xx it retries. */
export function feedCheck(failure: unknown, up: boolean): "ok" | "ended" | "lost" {
  if (failure === null) return "ok";
  if (failure instanceof HttpError) return failure.status === 401 || failure.status === 403 ? "ended" : "lost";
  return up ? "ended" : "lost";
}

/** The change subscription keeps the socket (and its connection state) open. */
export function useShellData() {
  const env = useRelayEnvironment();
  const [shell, setShell] = useState<ShellDataQuery$data | null>(null);
  const [status, setStatus] = useState<HubStatus | null>(null);
  const [loadedAt, setLoadedAt] = useState<Date | null>(null);
  const up = useStore(reachable);
  const signedIn = useStore(session);

  const boot = useCallback(
    () =>
      fetchQuery<ShellDataQuery>(env, shellQuery, {}, { fetchPolicy: "network-only" })
        .toPromise()
        .then((d) => {
          if (!d) return;
          setShell(d);
          setStatus(d.hubStatus);
          setLoadedAt(new Date());
          reachable.set(true);
          if (session.get() !== "expired") session.set("signedIn");
        }, lost),
    [env],
  );

  const ask = useCallback(
    (): Promise<unknown> =>
      fetchQuery<ShellDataStatusQuery>(env, statusQuery, {}, { fetchPolicy: "network-only" })
        .toPromise()
        .then(
          (d) => {
            if (!d) return noStatus;
            setStatus(d.hubStatus);
            setLoadedAt(new Date());
            reachable.set(true);
            return null;
          },
          (e: unknown) => {
            lost(e);
            return e;
          },
        ),
    [env],
  );

  const refresh = useCallback((): Promise<boolean> => ask().then((e) => e === null), [ask]);

  useEffect(() => void boot(), [boot]);

  useEffect(() => {
    if (!shell) return;
    const timer = window.setInterval(() => void refresh(), statusEveryMs);
    return () => window.clearInterval(timer);
  }, [shell, refresh]);

  useEffect(() => {
    if (!shell || signedIn !== "signedIn") return;
    return followChanges({
      head: () =>
        fetchQuery<ShellDataHeadQuery>(env, headQuery, {}, { fetchPolicy: "network-only" })
          .toPromise()
          .then((d) => d?.hubStatus.lastSeq ?? null),
      subscribe: (afterSeq, on) => {
        const sub = requestSubscription<ShellDataChangesSubscription>(env, {
          subscription: changesSubscription,
          variables: { afterSeq },
          onNext: (r) => {
            if (!r) return;
            const c = r.changes;
            on.next({ seq: c.seq, truncated: c.truncated, entity: c.entity ?? null, entityId: c.entityId ?? null, op: c.op ?? null, at: c.at ?? null, agent: c.agent ?? null, session: c.session ?? null });
          },
          onCompleted: on.ended,
          onError: on.ended,
        });
        return () => sub.dispose();
      },
      check: () => ask().then((e) => feedCheck(e, reachable.get())),
    });
  }, [env, shell, signedIn, ask]);

  useEffect(() => {
    if (up && shell) void refresh();
  }, [up, shell, refresh]);

  return { shell, status, loadedAt, refresh, boot };
}

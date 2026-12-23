import { createClient } from "graphql-ws";
import { Environment, Network, Observable, RecordSource, Store, type FetchFunction, type GraphQLResponse, type RequestParameters, type SubscribeFunction, type Variables } from "relay-runtime";

export interface EnvironmentOptions {
  fetch: typeof fetch;
  /** The graphql-ws endpoint, `ws://<site host>/graphql`. */
  wsUrl: string;
  /** Production: send persisted operation ids; development: send the query text. */
  persisted: boolean;
  /** Every 401 to a POST to /graphql: the sign-in cookie is gone (the "Signed out" banner). It gets what `stamp` returned
   * as that request went out, so the caller can tell a 401 of a session it has replaced since. */
  onUnauthorized?: (sentAt?: number) => void;
  /** Every answer the hub refuses with READ_ONLY: a write from a read-only agent session. */
  onReadOnly?: () => void;
  /** Read as each POST goes out. */
  stamp?: () => number;
  /** "connected" when the subscription socket is acknowledged, "disconnected" on every close but a clean
   * one (1000) and on every failed attempt; it keeps retrying, so a run of "disconnected" without
   * "connected" means unreachable. */
  onConnection?: (state: "connected" | "disconnected") => void;
  /** Whether a socket may be dialled now (the page is signed in) and a listener for its changes: no handshake, first or
   * retried, goes out while `now()` is false - the hub would refuse it with 401 - and the next change to true dials. */
  connectable?: { now: () => boolean; subscribe: (listener: () => void) => () => void };
}

/** Resolves when `c` allows a dial: at once, or at the change that allows it. */
function whenConnectable(c: EnvironmentOptions["connectable"]): Promise<void> {
  if (!c || c.now()) return Promise.resolve();
  return new Promise((resolve) => {
    const off = c.subscribe(() => {
      if (!c.now()) return;
      off();
      resolve();
    });
  });
}

/** A /graphql refusal: 401 and 403 always, any other failure without a JSON body. */
export class HttpError extends Error {
  constructor(readonly status: number) {
    super(`graphql: HTTP ${status}`);
  }
}

/** A /graphql request that got no answer at all (the hub stopped or restarting, the network gone); `cause` is the fetch's own
 * error. Its message stays the fetch's, so a log line reads as before. */
export class HubUnreachable extends Error {
  constructor(cause: unknown) {
    super(cause instanceof Error ? cause.message : "graphql: no answer", { cause });
  }
}

function request(params: RequestParameters, variables: Variables, persisted: boolean) {
  if (persisted) {
    if (!params.id) throw new Error(`graphql: ${params.name} has no persisted id`);
    return { id: params.id, variables };
  }
  if (!params.text) throw new Error(`graphql: ${params.name} has no query text`);
  return { query: params.text, variables };
}

/** How many times a read is sent again because writes answered while it was out. */
export const maxReadAgain = 2;
/** How long a read to be sent again waits for the writes still out to answer before it goes anyway. */
export const readAgainWaitMs = 5000;

/** A fetch or a body read failed: its TypeError (no connection, or the connection cut mid-answer) is HubUnreachable; an abort
 * (Relay dropping the request), a SyntaxError (a body that is not JSON) or any other error stays as it is. */
const lostAnswer = (e: unknown, signal: AbortSignal): unknown => (e instanceof TypeError && !signal.aborted ? new HubUnreachable(e) : e);

const refusal = (e: unknown) => e instanceof HttpError && (e.status === 401 || e.status === 403);

export function createEnvironment(opts: EnvironmentOptions): Environment {
  // successful mutation answers so far: a read sent before one of them may carry what that write replaced
  let writes = 0;
  // mutations sent and not answered yet, and the re-sends waiting for them to answer
  let writing = 0;
  const waiting = new Set<() => void>();
  const writesAnswered = (signal: AbortSignal) =>
    new Promise<void>((resolve) => {
      if (writing === 0) return resolve();
      const done = () => {
        clearTimeout(timer);
        signal.removeEventListener("abort", done);
        waiting.delete(done);
        resolve();
      };
      const timer = setTimeout(done, readAgainWaitMs);
      signal.addEventListener("abort", done);
      waiting.add(done);
    });
  const post = (params: RequestParameters, variables: Variables, signal: AbortSignal): Promise<GraphQLResponse> => {
    const sentAt = opts.stamp?.();
    return opts
      .fetch("/graphql", {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json", "X-AgentsHub-Site": "1" },
        body: JSON.stringify(request(params, variables, opts.persisted)),
        signal,
      })
      .catch((e: unknown) => {
        throw lostAnswer(e, signal);
      })
      .then(async (res) => {
        if (res.status === 401) opts.onUnauthorized?.(sentAt);
        if (res.status === 401 || res.status === 403 || (!res.ok && !(res.headers.get("Content-Type") ?? "").includes("json"))) throw new HttpError(res.status);
        const answer = (await res.json().catch((e: unknown) => {
          throw lostAnswer(e, signal);
        })) as GraphQLResponse;
        const errors = "errors" in answer ? answer.errors : undefined;
        if (errors?.some((e) => (e as { extensions?: { code?: unknown } }).extensions?.code === "READ_ONLY")) opts.onReadOnly?.();
        return answer;
      });
  };
  // A read that a write's answer overtook (a slow read sent before the write committed) would put the old values back
  // over the write's in the store: it is sent again instead, once the writes still out have answered (bounded), so the
  // answer that reaches the store saw them. A re-send that fails keeps the answer the read had; a refusal still surfaces.
  const read = async (params: RequestParameters, variables: Variables, signal: AbortSignal): Promise<GraphQLResponse> => {
    let had: GraphQLResponse | undefined;
    for (let again = 0; ; again++) {
      const at = writes;
      let answer: GraphQLResponse;
      try {
        answer = await post(params, variables, signal);
      } catch (e) {
        if (had && !signal.aborted && !refusal(e)) return had;
        throw e;
      }
      if (writes === at || again === maxReadAgain) return answer;
      had = answer;
      await writesAnswered(signal);
      if (signal.aborted) return answer;
    }
  };
  // only a write the hub took (an answer without errors) makes an overtaken read stale
  const write = async (params: RequestParameters, variables: Variables, signal: AbortSignal): Promise<GraphQLResponse> => {
    writing++;
    try {
      const answer = await post(params, variables, signal);
      if (!("errors" in answer) || !answer.errors?.length) writes++;
      return answer;
    } finally {
      writing--;
      if (writing === 0) for (const done of [...waiting]) done();
    }
  };
  const fetchFn: FetchFunction = (params, variables) =>
    Observable.create<GraphQLResponse>((sink) => {
      // Relay unsubscribes a request it no longer wants: the fetch is aborted and no read is sent again
      const abort = new AbortController();
      (params.operationKind === "mutation" ? write : read)(params, variables, abort.signal).then(
        (answer) => {
          if (abort.signal.aborted) return;
          sink.next(answer);
          sink.complete();
        },
        (e: unknown) => {
          if (!abort.signal.aborted) sink.error(e instanceof Error ? e : new Error("graphql: request failed", { cause: e }));
        },
      );
      return () => abort.abort();
    });

  const ws = createClient({
    // every dial, the first and each retry, waits for a signed-in page: signed out it would only meet a 401 handshake
    url: () => whenConnectable(opts.connectable).then(() => opts.wsUrl),
    // the socket closes as its last stream ends, so a resubscribe is a new handshake with the cookie as it is now (D121)
    lazy: true,
    lazyCloseTimeout: 0,
    retryAttempts: Infinity,
    retryWait: (retries) => new Promise((resolve) => setTimeout(resolve, Math.min(500 * 2 ** retries, 5000))),
    on: {
      connected: () => opts.onConnection?.("connected"),
      // 1000 is a clean close: the idle client closing its own socket, not a lost hub
      closed: (event) => {
        if ((event as { code?: number } | undefined)?.code !== 1000) opts.onConnection?.("disconnected");
      },
    },
  });

  const subscribeFn: SubscribeFunction = (params, variables) =>
    Observable.create<GraphQLResponse>((sink) => {
      // graphql-ws sends this same object again on every reconnect, so the resubscribe carries
      // the last seq seen. Its subscribe message needs a query string: a persisted id goes with "".
      const vars: Variables = { ...variables };
      const r = request(params, vars, opts.persisted);
      const payload = "id" in r ? { id: r.id, query: "", variables: vars } : r;
      let ended = false;
      // the hub ends the subscription with SESSION_ENDED at sign-out and at the expiry of the socket's handshake ticket,
      // which a cookie slid over HTTP outlives: so it ends the stream as a 401 error and raises no banner itself - the
      // caller asks over HTTP, whose 401 does (D121); it is not subscribed again here
      const sessionEnded = (errors: unknown) => {
        if (ended || !Array.isArray(errors) || !errors.some((e) => (e as { extensions?: { code?: unknown } })?.extensions?.code === "SESSION_ENDED")) return false;
        ended = true;
        sink.error(new HttpError(401));
        return true;
      };
      const dispose = ws.subscribe(payload, {
        next: (res) => {
          if (sessionEnded(res.errors)) {
            dispose();
            return;
          }
          const root = res.data && Object.values(res.data)[0];
          if ("afterSeq" in vars && root && typeof root === "object" && "seq" in root && root.seq != null) vars.afterSeq = root.seq;
          sink.next(res as GraphQLResponse);
        },
        error: (e) => {
          if (!sessionEnded(e)) sink.error(e instanceof Error ? e : new Error("graphql-ws: subscription failed", { cause: e }));
        },
        complete: () => {
          if (!ended) sink.complete();
        },
      });
      return dispose;
    });

  return new Environment({ network: Network.create(fetchFn, subscribeFn), store: new Store(new RecordSource()) });
}

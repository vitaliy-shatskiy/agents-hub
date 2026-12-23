import type { ReactNode } from "react";
import { RelayEnvironmentProvider } from "react-relay";
import { createEnvironment, type EnvironmentOptions } from "@agentshub/core/relay/environment";

export interface HubCall {
  name: string;
  variables: Record<string, unknown>;
}

/** The response body (`{ data }` or `{ errors }`), a `Response` as it is, or a promise of either. */
export type HubHandlers = Record<string, (variables: Record<string, unknown>) => unknown>;

/** A Relay environment whose `fetch` answers by operation name; an unhandled one answers a GraphQL error. No
 * socket is opened (the client is lazy). */
export function fakeHub(handlers: HubHandlers, session: Pick<EnvironmentOptions, "onUnauthorized" | "stamp"> = {}) {
  const calls: HubCall[] = [];
  const fetch = async (_input: RequestInfo | URL, init?: RequestInit) => {
    const body = JSON.parse(init?.body as string) as { query: string; variables: Record<string, unknown> };
    const name = /(?:query|mutation)\s+(\w+)/.exec(body.query)?.[1] ?? "?";
    calls.push({ name, variables: body.variables });
    const handler = handlers[name];
    const answer = handler ? await handler(body.variables) : { errors: [{ message: `fake hub: no handler for ${name}` }] };
    if (answer instanceof Response) return answer;
    return new Response(JSON.stringify(answer), { status: 200, headers: { "Content-Type": "application/json" } });
  };
  const env = createEnvironment({ fetch: fetch, wsUrl: "ws://fake/graphql", persisted: false, ...session });
  const wrapper = ({ children }: { children: ReactNode }) => <RelayEnvironmentProvider environment={env}>{children}</RelayEnvironmentProvider>;
  return { env, calls, wrapper, named: (name: string) => calls.filter((c) => c.name === name) };
}

export function deferred<T>() {
  let resolve: (v: T) => void = () => undefined;
  const promise = new Promise<T>((r) => (resolve = r));
  return { promise, resolve };
}

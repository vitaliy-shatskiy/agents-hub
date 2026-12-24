import type { ReactNode } from "react";
import { RelayEnvironmentProvider } from "react-relay";
import { Environment, Network, Observable, RecordSource, Store, type GraphQLResponse } from "relay-runtime";
import { fakeHub, type HubHandlers } from "../../tasks/fakeHub";

export interface FakeSub {
  variables: Record<string, unknown>;
  sink: { next: (v: GraphQLResponse) => void; complete: () => void };
  disposed: boolean;
}

/** `fakeHub` for queries and mutations, plus subscriptions the test drives by hand. */
export function fakeDirHub(handlers: HubHandlers) {
  const hub = fakeHub(handlers);
  const subs: FakeSub[] = [];
  const network = Network.create(
    (params, variables, cacheConfig) => hub.env.getNetwork().execute(params, variables, cacheConfig),
    (_params, variables) =>
      Observable.create<GraphQLResponse>((sink) => {
        const s: FakeSub = { variables, sink, disposed: false };
        subs.push(s);
        return () => {
          s.disposed = true;
        };
      }),
  );
  const env = new Environment({ network, store: new Store(new RecordSource()) });
  const wrapper = ({ children }: { children: ReactNode }) => <RelayEnvironmentProvider environment={env}>{children}</RelayEnvironmentProvider>;
  const open = (id: string) => subs.filter((s) => s.variables.id === id && !s.disposed);
  const step = (id: string, step: number, name: string, o: { done?: boolean; error?: string | null } = {}) => {
    for (const s of open(id)) s.sink.next({ data: { directorySwitch: { directory: `k-${id}`, step, of: 4, name, done: o.done ?? false, error: o.error ?? null } } });
  };
  return { ...hub, env, wrapper, subs, open, step };
}

const target = (action: string, id: string) => ({ action, subject: `key-of-${id}` });

export function dirNode(id: string, o: Record<string, unknown> = {}) {
  return {
    id,
    key: `key-of-${id}`,
    path: `C:\\memory\\${id}`,
    orgName: "Personal",
    work: false,
    noProject: false,
    cards: 3,
    facts: 9,
    state: "SHADOW",
    configOrder: 0,
    project: { id: `P-${id}`, name: id },
    shownBy: [{ id: `P-${id}`, name: id }],
    importStepUp: target("import-directory", id),
    switchStepUp: target("switch-directory", id),
    switchBackStepUp: target("switch-back-directory", id),
    ...o,
  };
}

export const listAnswer = (items: ReturnType<typeof dirNode>[]) => ({
  data: {
    memoryDirectories: {
      items,
      switched: items.filter((d) => d.state === "SWITCHED").length,
      total: items.length,
      inProgress: items.find((d) => d.state === "SWITCHING") ? { id: items.find((d) => d.state === "SWITCHING")!.id } : null,
    },
  },
});

export const comparisonAnswer = (o: { identical?: boolean; differing?: number; card?: string | null } = {}) => ({
  data: {
    directoryComparison: {
      identical: o.identical ?? true,
      differing: o.differing ?? 0,
      firstDifferingCard: o.card ? { id: o.card } : null,
    },
  },
});

export const checkAnswer = (o: Partial<{ ready: boolean; reasons: string[]; cardFiles: string[]; cardFileCount: number; workBeforePersonal: boolean }> = {}) => {
  const cardFiles = o.cardFiles ?? ["notes.md", "people.md"];
  return {
    data: {
      checkSwitch: {
        directory: "x",
        ready: o.ready ?? true,
        reasons: o.reasons ?? [],
        cardFiles,
        cardFileCount: o.cardFileCount ?? cardFiles.length,
        workBeforePersonal: o.workBeforePersonal ?? false,
      },
    },
  };
};

const json = (status: number, body: unknown = {}) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

export function stepUpFetch(grant = "g-1") {
  return (path: string, init?: RequestInit) => {
    if (path === "/auth/stepup/options") return Promise.resolve(json(200, { challenge: "c" }));
    if (path === "/auth/stepup/complete") return Promise.resolve(json(200, { grant }));
    void init;
    return Promise.resolve(json(404));
  };
}

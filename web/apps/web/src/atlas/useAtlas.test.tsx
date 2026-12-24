// @vitest-environment jsdom
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { RelayEnvironmentProvider } from "react-relay";
import { Environment, Network, RecordSource, Store, type RequestParameters, type Variables } from "relay-runtime";
import { afterEach, describe, expect, it, vi } from "vitest";
import { atlasViewIds } from "@agentshub/core/atlas/views";
import { changeBus } from "../shell/changeBus";
import { frameError, useAtlas, type AtlasScope } from "./useAtlas";

const at = "2026-10-10T12:00:00Z";
const past = "2026-10-01T08:00:00Z";
const scope: AtlasScope = { project: "cafe", org: null };

const node = (ref: string) => ({ ref, kind: "skill", key: ref.slice(6), label: "", work: false, unresolved: false, attrs: [], sourcePath: null, line: null, sourceChanged: null, offSwitch: null, projectKeys: [] });
const gen = (id: string) => ({ id, at, by: "push", slots: 1, added: 0, removed: 0, dropped: 0, attrsChanged: 0, problems: 0, notes: 0, counted: true, views: ["LANDSCAPE", "HOOKS"], countedOrgIds: [1, 2] });

/** The set now holds skill:now, the set at an instant skill:then; generations come in two pages. */
function answer(name: string, v: Readonly<Record<string, unknown>>): unknown {
  switch (name) {
    case "useAtlasHomeQuery":
      return {
        atlasHome: {
          views: [],
          generation: null,
          readAt: at,
          scenarios: [
            { key: "r@scenario:write", label: "A CLI write" },
            { key: "r@scenario:read", label: "" },
          ],
        },
      };
    case "useAtlasTaskOverlayQuery":
      return { atlasTaskOverlay: { containers: (v.containers as string[]).map((container) => ({ container, counts: [{ status: "open", count: 2 }] })), total: 3, readAt: at } };
    case "useAtlasViewQuery":
      if (v.view === "PROJECT")
        return {
          atlasView: {
            view: v.view,
            nodes: [
              { ...node("skill:now"), projectKeys: ["cafe"] },
              { ...node("container:hub"), kind: "container", key: "hub", projectKeys: ["cafe"] },
              { ...node("container:cli"), kind: "container", key: "cli", projectKeys: ["cafe"] },
              { ...node("container:other"), kind: "container", key: "other", projectKeys: ["bar"] },
            ],
            edges: [],
            nodesCapped: false,
            edgesCapped: false,
            edgesTotal: 0,
            attrsCapped: false,
            generation: null,
            asOf: v.asOf ?? null,
            readAt: at,
          },
        };
      return {
        atlasView: { view: v.view, nodes: [node(v.asOf ? "skill:then" : "skill:now")], edges: [], nodesCapped: false, edgesCapped: false, edgesTotal: 0, attrsCapped: false, generation: null, asOf: v.asOf ?? null, readAt: at },
      };
    case "useAtlasSearchQuery":
      return { atlasSearch: [{ view: "LANDSCAPE", total: 1, hits: [{ ref: "skill:now", kind: "skill", key: "now", label: "", work: false }] }] };
    case "useAtlasNodeQuery":
      return {
        atlasNode: {
          node: node(v.ref as string),
          edges: {
            edges: [
              {
                node: {
                  edge: { id: "e1", from: v.ref, to: "file:run.ps1", kind: "references", origin: "skills", sourcePath: null, work: false },
                  other: { id: "n1", ref: "file:run.ps1", kind: "file", key: "run.ps1", label: "", work: false, unresolved: false },
                  outgoing: true,
                },
              },
            ],
          },
          asOf: v.asOf ?? null,
        },
      };
    case "useAtlasGenerationsQuery":
      return v.after
        ? { atlasGenerations: { edges: [{ cursor: "c2", node: gen("g2") }], pageInfo: { hasNextPage: false, endCursor: "c2" } } }
        : {
            atlasGenerations: { edges: [{ cursor: "c1", node: gen("g1") }], pageInfo: { hasNextPage: true, endCursor: "c1" } },
            atlasSourceVerdicts: {
              edges: [
                { cursor: "k2", node: { id: "AtlasSourceCheck:2", at: "2026-10-10T12:10:00Z", view: "LANDSCAPE", outcome: "not-run", sourcesChanged: 0, reason: "read failed", orgId: 2 } },
                { cursor: "k1", node: { id: "AtlasSourceCheck:1", at: "2026-10-10T12:10:00Z", view: "LANDSCAPE", outcome: "unchanged", sourcesChanged: 0, reason: null, orgId: 1 } },
              ],
              pageInfo: { hasNextPage: false, endCursor: "k1" },
            },
          };
  }
  throw new Error(`unexpected ${name}`);
}

/** `fail` names the queries answered with a GraphQL error; `edit` changes an answer. */
function hub(fail: ReadonlySet<string> = new Set(), edit: (name: string, data: unknown) => unknown = (_, d) => d) {
  const calls: { name: string; v: Readonly<Record<string, unknown>> }[] = [];
  const env = new Environment({
    network: Network.create((op: RequestParameters, v: Variables) => {
      calls.push({ name: op.name, v });
      if (fail.has(op.name)) return Promise.resolve({ data: null, errors: [{ message: "refused" }] } as never);
      return Promise.resolve({ data: edit(op.name, answer(op.name, v)) } as never);
    }),
    store: new Store(new RecordSource()),
  });
  const wrapper = ({ children }: { children: ReactNode }) => <RelayEnvironmentProvider environment={env}>{children}</RelayEnvironmentProvider>;
  return { calls, wrapper, named: (name: string) => calls.filter((c) => c.name === name) };
}

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

/** Flushes every pending answer and timer within `ms` on fake time, for a negative check. */
async function pastWindow(ms: number) {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
}

describe("useAtlas", () => {
  it("under diff a node the set then holds is read from it - a node removed since asks the server nothing; a node neither set holds is read alone once", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas("landscape", scope, past, true, null, "skill:then"), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.set.data && result.current.then.data).toBeTruthy());
    await pastWindow(20);
    expect(h.named("useAtlasNodeQuery")).toHaveLength(0);
    expect(result.current.node.data).toBeNull();
    expect(result.current.node.loading).toBe(false);
    const other = hub();
    const o = renderHook(() => useAtlas("landscape", scope, past, true, null, "skill:nowhere"), { wrapper: other.wrapper });
    await waitFor(() => expect(o.result.current.node.data).toBeTruthy());
    expect(other.named("useAtlasNodeQuery").map((c) => [c.v.ref, c.v.asOf])).toEqual([["skill:nowhere", null]]);
  });

  it("under diff the set reads now (asOf null) and `then` reads at the past instant", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas("landscape", scope, past, true, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.set.data && result.current.then.data).toBeTruthy());

    expect(
      h
        .named("useAtlasViewQuery")
        .map((c) => c.v.asOf)
        .sort(),
    ).toEqual([null, past].sort());
    expect(result.current.set.data!.nodes.map((n) => n.ref)).toEqual(["skill:now"]);
    expect(result.current.then.data!.nodes.map((n) => n.ref)).toEqual(["skill:then"]);
  });

  it("without diff the set reads at asOf, the set now is read beside it for the banner's numbers, and nothing reads `then`", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas("landscape", scope, past, false, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.set.data && result.current.now.data).toBeTruthy());
    expect(
      h
        .named("useAtlasViewQuery")
        .map((c) => c.v.asOf)
        .sort(),
    ).toEqual([past, null].sort());
    expect(result.current.then.data).toBeNull();
    expect(h.named("useAtlasTaskOverlayQuery")).toHaveLength(0);
  });

  it("the Tasks overlay is read live for the project's containers of the set, in the scope - and never as of an instant", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas("project", scope, null, false, null, null, "cafe"), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.tasks.data).toBeTruthy());
    expect(h.named("useAtlasTaskOverlayQuery").map((c) => c.v)).toEqual([{ project: "cafe", containers: ["cli", "hub"], scope: { project: "cafe", org: null } }]);
    expect(result.current.tasks.data).toEqual({ readAt: at, total: 3, containers: ["cli", "hub"].map((container) => ({ container, counts: [{ status: "open", count: 2 }] })) });
    const off = hub();
    const quiet = renderHook(() => useAtlas("project", scope, null, false, null), { wrapper: off.wrapper });
    await waitFor(() => expect(quiet.result.current.set.data).toBeTruthy());
    expect(off.named("useAtlasTaskOverlayQuery")).toHaveLength(0);
    const then = hub();
    const pastView = renderHook(() => useAtlas("project", scope, past, false, null, null, "cafe"), { wrapper: then.wrapper });
    await waitFor(() => expect(pastView.result.current.set.data && pastView.result.current.now.data).toBeTruthy());
    expect(then.named("useAtlasTaskOverlayQuery")).toHaveLength(0);
    expect(pastView.result.current.tasks.data).toBeNull();
  });

  it("sends the scope on all four queries", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas("landscape", scope, null, false, "brew"), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.home.data && result.current.set.data && result.current.search.data && result.current.generations.rows.length).toBeTruthy());

    const names = ["useAtlasHomeQuery", "useAtlasViewQuery", "useAtlasSearchQuery", "useAtlasGenerationsQuery"];
    for (const name of names)
      expect(
        h.named(name).map((c) => c.v.scope),
        name,
      ).toEqual([{ project: "cafe", org: null }]);
  });

  it("the home carries the Dynamic row's scenarios, a label-less one by its key", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas(null, scope, null, false, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.home.data).not.toBeNull());
    expect(result.current.home.data?.scenarios).toEqual([
      { key: "r@scenario:write", label: "A CLI write" },
      { key: "r@scenario:read", label: "r@scenario:read" },
    ]);
  });

  it("in an as-of view the home carries no scenarios: the live list is never the instant's", async () => {
    const h = hub();
    const initialProps: { asOf: string | null } = { asOf: past };
    const { result, rerender } = renderHook(({ asOf }: { asOf: string | null }) => useAtlas("landscape", scope, asOf, false, null), { wrapper: h.wrapper, initialProps });
    await waitFor(() => expect(result.current.home.data).not.toBeNull());
    expect(result.current.home.data?.scenarios).toEqual([]);
    rerender({ asOf: null });
    await waitFor(() => expect(result.current.home.data?.scenarios?.map((s) => s.key)).toEqual(["r@scenario:write", "r@scenario:read"]));
    rerender({ asOf: past });
    expect(result.current.home.data).not.toBeNull();
    expect(result.current.home.data?.scenarios).toEqual([]);
  });

  it("reads the generations 50 a page, the next page after the last cursor, appended", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas(null, scope, null, false, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.generations.rows.map((r) => r.id)).toEqual(["g1"]));
    expect(result.current.generations.hasMore).toBe(true);

    act(() => result.current.generations.more());
    await waitFor(() => expect(result.current.generations.rows.map((r) => r.id)).toEqual(["g1", "g2"]));
    expect(h.named("useAtlasGenerationsQuery").map((c) => [c.v.first, c.v.after])).toEqual([
      [50, null],
      [50, "c1"],
    ]);
    expect(result.current.generations.hasMore).toBe(false);
  });

  it("a generation row carries its views and its push's source checks, read with the first page only", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas(null, scope, null, false, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.generations.rows.map((r) => r.id)).toEqual(["g1"]));

    const g1 = result.current.generations.rows[0];
    expect(g1?.views).toEqual(["landscape", "hooks"]);
    expect(g1?.checks).toEqual([{ view: "landscape", outcome: "not-run", sourcesChanged: 0, reason: "read failed" }]);
    act(() => result.current.generations.more());
    await waitFor(() => expect(result.current.generations.rows.map((r) => r.id)).toEqual(["g1", "g2"]));
    expect(h.named("useAtlasGenerationsQuery").map((c) => c.v.checks)).toEqual([true, false]);
    expect(result.current.generations.rows[0]?.checks).toHaveLength(1);
  });

  it("a check page with more rows past it drops its oldest run: a single run cut by the page says nothing, never a part of it", async () => {
    const h = hub(new Set(), (name, d) => {
      const page = d as { atlasSourceVerdicts?: object };
      return name === "useAtlasGenerationsQuery" && page.atlasSourceVerdicts ? { ...page, atlasSourceVerdicts: { ...page.atlasSourceVerdicts, pageInfo: { hasNextPage: true, endCursor: "k1" } } } : d;
    });

    const { result } = renderHook(() => useAtlas(null, scope, null, false, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.generations.rows.map((r) => r.id)).toEqual(["g1"]));

    expect(result.current.generations.rows[0]?.checks).toBeUndefined();
  });

  it("an atlas-generation event re-reads nothing and only raises the pill; Refresh re-reads every query, the search included", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas(null, scope, null, false, "brew"), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.home.data && result.current.search.data && result.current.generations.rows.length).toBeTruthy());
    const before = h.calls.length;

    act(() => changeBus.emit({ seq: 1, truncated: false, entity: "atlas-generation", entityId: 7, op: "insert", at, agent: null, session: null }));
    await pastWindow(20);
    expect(result.current.regenerated).toBe(1);
    expect(h.calls.length).toBe(before);
    expect(result.current.home.data).not.toBeNull();

    act(() => result.current.refresh());
    await waitFor(() => expect(h.named("useAtlasSearchQuery")).toHaveLength(2));
    expect(h.named("useAtlasHomeQuery")).toHaveLength(2);
    expect(h.named("useAtlasGenerationsQuery")).toHaveLength(2);
    expect(result.current.regenerated).toBe(0);
  });

  it("a failed generations read is the Activity's error, not only a console line", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    const h = hub(new Set(["useAtlasGenerationsQuery"]));
    const { result } = renderHook(() => useAtlas(null, scope, null, false, null), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.generations.error).toBeTruthy());
    expect(result.current.generations.loading).toBe(false);
  });

  it("reads the selected node alone (atlasNode, at the set's instant) only when the capped set lacks it", async () => {
    const h = hub();
    const inSet = renderHook(() => useAtlas("landscape", scope, past, false, null, "skill:then"), { wrapper: h.wrapper });
    await waitFor(() => expect(inSet.result.current.set.data).toBeTruthy());
    await pastWindow(20);
    expect(h.named("useAtlasNodeQuery")).toEqual([]);
    expect(inSet.result.current.node.data).toBeNull();

    const { result } = renderHook(() => useAtlas("landscape", scope, past, false, null, "skill:far"), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.node.data).toBeTruthy());
    expect(h.named("useAtlasNodeQuery").map((c) => c.v)).toEqual([{ view: "LANDSCAPE", ref: "skill:far", scope: { project: "cafe", org: null }, asOf: past }]);
    expect(result.current.node.data!.nodes.map((n) => n.ref)).toEqual(["skill:far", "file:run.ps1"]);
    expect(result.current.node.data!.edges.map((e) => [e.from, e.kind, e.to])).toEqual([["skill:far", "references", "file:run.ps1"]]);
  });

  it("frameError: the frame's Banner says a home, set or then error, never the search's", () => {
    const ok = { data: null, loading: false, error: null };
    expect(frameError({ home: ok, set: ok, then: ok, search: { ...ok, error: "too long" } })).toBeNull();
    expect(frameError({ home: ok, set: { ...ok, error: "set" }, then: { ...ok, error: "then" }, search: { ...ok, error: "too long" } })).toBe("set");
    expect(frameError({ home: { ...ok, error: "home" }, set: ok, then: ok, search: ok })).toBe("home");
    expect(frameError({ home: ok, set: ok, then: { ...ok, error: "then" }, search: ok })).toBe("then");
    expect(frameError({ home: ok, set: ok, then: ok, search: ok, tasks: { ...ok, error: "tasks" } } as Parameters<typeof frameError>[0])).toBeNull();
    expect(frameError({ home: ok, set: ok, then: ok, search: ok, now: { ...ok, error: "now" } })).toBe("now");
  });

  it("a selected stack (node=stack:<group>) is never read as a node", async () => {
    const h = hub();
    const { result } = renderHook(() => useAtlas("landscape", scope, null, false, null, "stack:kind:skill"), { wrapper: h.wrapper });
    await waitFor(() => expect(result.current.set.data).toBeTruthy());
    await pastWindow(20);
    expect(h.named("useAtlasNodeQuery")).toEqual([]);
    expect(result.current.node.loading).toBe(false);
  });

  it("no view reads a stack id from the server: every view of the Atlas, a stack that is drawn or one that is gone", async () => {
    for (const view of atlasViewIds) {
      const h = hub();
      const { result, unmount } = renderHook(() => useAtlas(view, scope, null, false, null, "stack:kind:gone"), { wrapper: h.wrapper });
      await waitFor(() => expect(result.current.set.data).toBeTruthy());
      await pastWindow(10);
      expect(h.named("useAtlasNodeQuery"), view).toEqual([]);
      expect(result.current.node.loading, view).toBe(false);
      unmount();
    }
  });
});

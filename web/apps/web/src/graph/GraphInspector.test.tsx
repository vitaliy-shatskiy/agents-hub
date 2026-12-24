import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { parseGraphUrl } from "@agentshub/core/graph/url";
import { walkF, wn } from "@agentshub/core/graph/testing/walks";
import type { WalkData } from "@agentshub/core/graph/view";
import { location$, navigate } from "../routes";
import { fakeHub } from "../tasks/fakeHub";
import { GraphInspector, type PileInfo } from "./GraphInspector";
import { GraphScreen } from "./GraphScreen";

vi.mock("../ui/diagram/measure", () => ({
  createPlateMeasurer: () => Promise.resolve((text: string, icon: boolean) => text.length * 7 + 12 + (icon ? 16 : 0)),
}));

afterEach(() => {
  cleanup();
  navigate("/", true);
});

const split = (ref: string) => [ref.slice(0, ref.indexOf(":")), ref.slice(ref.indexOf(":") + 1)] as const;
function gnode(ref: string, o: Record<string, unknown> = {}) {
  const [kind, key] = split(ref);
  return { id: `gn:${ref}`, ref, kind, key, label: key, work: false, unresolved: false, fact: null, task: null, ...o };
}
interface Row {
  id: string;
  outgoing?: boolean;
  kind: string;
  other: string;
  origin?: string;
  sourcePath?: string | null;
}
function edgeRow(r: Row, ref: string) {
  return {
    cursor: `c-${r.id}`,
    node: {
      outgoing: r.outgoing ?? true,
      edge: { id: r.id, from: ref, to: r.other, kind: r.kind, origin: r.origin ?? "agent", sourcePath: r.sourcePath ?? null, work: false },
      other: gnode(r.other),
    },
  };
}
interface Page {
  ref: string;
  total: number;
  byKind: { kind: string; count: number }[];
  rows: Row[];
  hasNext?: boolean;
  node?: Record<string, unknown>;
}
const page = (p: Page) => ({
  data: {
    graphNode: {
      ...gnode(p.ref, p.node),
      edges: {
        total: p.total,
        byKind: p.byKind,
        pageInfo: { hasNextPage: p.hasNext ?? false, endCursor: p.rows.length ? `c-${p.rows[p.rows.length - 1]!.id}` : null },
        edges: p.rows.map((r) => edgeRow(r, p.ref)),
      },
    },
  },
});
const rows = (from: number, to: number, kind: string): Row[] => Array.from({ length: to - from + 1 }, (_, i) => ({ id: `e${from + i}`, kind, other: `doc:f${from + i}` }));
const scope = { project: null, org: null };

interface MountOpts {
  node?: ReturnType<typeof wn> | null;
  pile?: PileInfo | null;
  isFocus?: boolean;
  onFocus?: (ref: string) => void;
}
function mount(selected: string, handler: (v: Record<string, unknown>) => unknown, o: MountOpts = {}) {
  const hub = fakeHub({ GraphInspectorQuery: handler });
  const onFocus = o.onFocus ?? vi.fn();
  const utils = render(
    <hub.wrapper>
      <GraphInspector selected={selected} node={o.node === undefined ? wn(selected) : o.node} pile={o.pile ?? null} scope={scope} isFocus={o.isFocus ?? false} onFocus={onFocus} />
    </hub.wrapper>,
  );
  return { ...utils, hub, onFocus };
}
const inspector = () => screen.getByRole("region", { name: "Inspector" });
const focusRows = () => within(inspector()).getAllByRole("button", { name: /^Focus / });

describe("GraphInspector", () => {
  it("lists edges grouped by kind with the server counts (byKind), not the loaded rows", async () => {
    // 140 edges in all; the first page of 100 holds 60 of one type and 40 of the other.
    const page1 = page({
      ref: "card:hub",
      total: 140,
      byKind: [
        { kind: "links-to", count: 90 },
        { kind: "relates", count: 50 },
      ],
      rows: [...rows(1, 60, "links-to"), ...rows(61, 100, "relates")],
      hasNext: true,
    });
    mount("card:hub", () => page1);
    const links = await screen.findByRole("region", { name: "links-to, 90" });
    const relates = screen.getByRole("region", { name: "relates, 50" });
    expect(within(links).getAllByRole("button", { name: /^Focus / })).toHaveLength(60);
    expect(within(relates).getAllByRole("button", { name: /^Focus / })).toHaveLength(40);
    expect(within(links).getByText("90")).toBeTruthy();
    expect(within(relates).getByText("50")).toBeTruthy();
  });

  it("words the origin of every edge at the end of its row", async () => {
    mount("card:hub", () =>
      page({
        ref: "card:hub",
        total: 3,
        byKind: [{ kind: "links-to", count: 3 }],
        rows: [
          { id: "e1", kind: "links-to", other: "doc:a", origin: "parser:markdown", sourcePath: "docs/a.md" },
          { id: "e2", kind: "links-to", other: "doc:b", origin: "agent" },
          { id: "e3", kind: "links-to", other: "doc:c", origin: "commit:abc123" },
        ],
      }),
    );
    expect(await screen.findByText("parsed from a file")).toBeTruthy();
    expect(screen.queryByText("parsed from docs/a.md")).toBeNull();
    expect(screen.getByRole("button", { name: "Focus a" }).getAttribute("title")).toContain("parsed from docs/a.md");
    expect(screen.getByText("by hand")).toBeTruthy();
    expect(screen.getByText("from a commit")).toBeTruthy();
  });

  it("each edge row names its other end, so rows of one file tell apart", async () => {
    mount("card:hub", () =>
      page({
        ref: "card:hub",
        total: 2,
        byKind: [{ kind: "cites", count: 2 }],
        rows: [
          { id: "e1", kind: "cites", other: "fact:one", origin: "parser:markdown", sourcePath: "C:/Users/x/.claude/projects/p/memory/hub.md" },
          { id: "e2", kind: "cites", other: "fact:two", origin: "parser:markdown", sourcePath: "C:/Users/x/.claude/projects/p/memory/hub.md" },
        ],
      }),
    );
    const names = (await screen.findAllByRole("button", { name: /^Focus / })).map((b) => b.querySelector(".ah-links__title")?.textContent);
    expect(names).toEqual(["one", "two"]);
    expect(document.querySelector(".ah-graph__links")).not.toBeNull();
  });

  it("Show more appends page 2 without duplicates", async () => {
    const calls: Record<string, unknown>[] = [];
    mount("card:hub", (v) => {
      calls.push(v);
      const common = { ref: "card:hub", total: 140, byKind: [{ kind: "links-to", count: 140 }] };
      // Page 2 repeats e99 and e100: a row that moved between the reads.
      return v.after ? page({ ...common, rows: rows(99, 140, "links-to") }) : page({ ...common, rows: rows(1, 100, "links-to"), hasNext: true });
    });
    await screen.findByRole("region", { name: "links-to, 140" });
    expect(calls[0]).toMatchObject({ ref: "card:hub", first: 100, after: null });
    fireEvent.click(screen.getByRole("button", { name: "Show more" }));
    await waitFor(() => expect(focusRows()).toHaveLength(140));
    expect(calls[1]).toMatchObject({ after: "c-e100" });
    expect(screen.queryByRole("button", { name: "Show more" })).toBeNull();
  });

  it("says 100 of 140 edges until the last page, then the total", async () => {
    mount("card:hub", (v) => {
      const common = { ref: "card:hub", total: 140, byKind: [{ kind: "links-to", count: 140 }] };
      return v.after ? page({ ...common, rows: rows(101, 140, "links-to") }) : page({ ...common, rows: rows(1, 100, "links-to"), hasNext: true });
    });
    expect(await screen.findByText("100 of 140 edges")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Show more" }));
    expect(await screen.findByText("140 edges")).toBeTruthy();
    expect(screen.queryByText(/ of 140 edges/)).toBeNull();
  });

  it("a Show more that fails says so and keeps the rows", async () => {
    mount("card:hub", (v) => {
      const common = { ref: "card:hub", total: 140, byKind: [{ kind: "links-to", count: 140 }] };
      return v.after ? { errors: [{ message: "boom" }] } : page({ ...common, rows: rows(1, 100, "links-to"), hasNext: true });
    });
    await screen.findByText("100 of 140 edges");
    fireEvent.click(screen.getByRole("button", { name: "Show more" }));
    expect(await screen.findByText(/More edges could not be read: boom/)).toBeTruthy();
    expect(focusRows()).toHaveLength(100);
    expect(screen.getByText("100 of 140 edges")).toBeTruthy();
  });

  it("Open routes by kind: a task opens its card; a fact and a card have no Open (their screens are not here yet)", async () => {
    const task = { task: { code: "DEMO-12", title: "Fix the thing", status: "open", project: "DEMO", colourSlot: 2 } };
    const a = mount("task:DEMO-12", () => page({ ref: "task:DEMO-12", total: 0, byKind: [], rows: [], node: task }), { node: wn("task:DEMO-12", task) });
    await screen.findByText("Fix the thing");
    fireEvent.click(screen.getByRole("button", { name: "Open" }));
    expect(location$.get()).toBe("/tasks/DEMO-12");
    a.unmount();
    const b = mount("fact:f1", () => page({ ref: "fact:f1", total: 0, byKind: [], rows: [] }));
    await screen.findByRole("button", { name: "Focus" });
    expect(screen.queryByRole("button", { name: "Open" })).toBeNull();
    b.unmount();
    mount("card:c1", () => page({ ref: "card:c1", total: 0, byKind: [], rows: [] }));
    await screen.findByRole("button", { name: "Focus" });
    expect(screen.queryByRole("button", { name: "Open" })).toBeNull();
  });

  it("a task of an unconfirmed project has no colour swatch; a confirmed one has its slot", async () => {
    const task = (slot: number | null) => ({ task: { code: "DEMO-12", title: "Fix the thing", status: "open", project: "DEMO", colourSlot: slot } });
    const a = mount("task:DEMO-12", () => page({ ref: "task:DEMO-12", total: 0, byKind: [], rows: [], node: task(null) }), { node: wn("task:DEMO-12", task(null)) });
    await screen.findByText("Fix the thing");
    const bare = a.container.querySelector(".ah-project .ah-swatch")!;
    expect(bare.className).toContain("ah-swatch--none");
    expect(bare.className).not.toMatch(/ah-project-\d/);
    a.unmount();
    const b = mount("task:DEMO-12", () => page({ ref: "task:DEMO-12", total: 0, byKind: [], rows: [], node: task(3) }), { node: wn("task:DEMO-12", task(3)) });
    await screen.findByText("Fix the thing");
    expect(b.container.querySelector(".ah-project .ah-swatch")!.className).toContain("ah-project-3");
  });

  it("a missing link target says why and offers no write", async () => {
    mount("card-ref:no-such-card", () => ({ data: { graphNode: null }, errors: [{ message: "node card-ref:no-such-card does not exist", extensions: { code: "NOT_FOUND" } }] }), {
      node: wn("card-ref:no-such-card", { unresolved: true }),
    });
    expect(await screen.findByText("[[no-such-card]] matches no card")).toBeTruthy();
    expect(within(inspector()).queryAllByRole("button")).toHaveLength(0);
    expect(screen.queryByText(/Activity/)).toBeNull();
  });

  it("a live unresolved node (what the server sends for a missing [[card]]) says why and offers no write", async () => {
    // The server returns an unresolved card-ref node itself, with its edges, not a null.
    mount("card-ref:no-such-card", () => page({ ref: "card-ref:no-such-card", total: 1, byKind: [{ kind: "links-to", count: 1 }], rows: [{ id: "e1", kind: "links-to", other: "doc:a", outgoing: false }], node: { unresolved: true } }), {
      node: null,
    });
    expect(await screen.findByText("[[no-such-card]] matches no card")).toBeTruthy();
    expect(within(inspector()).queryAllByRole("button")).toHaveLength(0);
    expect(screen.queryByText(/Activity/)).toBeNull();
  });

  it("a Show more that gets no node says so in the catalogue's words", async () => {
    mount("card:hub", (v) => {
      const common = { ref: "card:hub", total: 140, byKind: [{ kind: "links-to", count: 140 }] };
      return v.after ? { data: { graphNode: null } } : page({ ...common, rows: rows(1, 100, "links-to"), hasNext: true });
    });
    await screen.findByText("100 of 140 edges");
    fireEvent.click(screen.getByRole("button", { name: "Show more" }));
    expect(await screen.findByText(/More edges could not be read: the hub sent no answer/)).toBeTruthy();
  });

  it("a pile selected before its data is here is never read as a node", async () => {
    const a = mount("pile:1:doc", () => page({ ref: "pile:1:doc", total: 0, byKind: [], rows: [] }), { node: null, pile: null });
    await actAsync(() => undefined);
    // A pile the picture does not hold says so, never an endless loading line or a blank inspector.
    expect(screen.getByText("Not in this picture")).toBeTruthy();
    expect(a.hub.named("GraphInspectorQuery")).toHaveLength(0);
  });

  it("a new read stamp (the walk was refreshed) reads the node again", async () => {
    const hub = fakeHub({ GraphInspectorQuery: (v) => page({ ref: String(v.ref), total: 0, byKind: [], rows: [] }) });
    const view = (stamp: number) => (
      <hub.wrapper>
        <GraphInspector selected="card:a" node={wn("card:a")} pile={null} scope={scope} isFocus={false} onFocus={() => undefined} readStamp={stamp} />
      </hub.wrapper>
    );
    const r = render(view(1));
    await screen.findByRole("heading", { name: "a" });
    await actAsync(() => r.rerender(view(1)));
    expect(hub.named("GraphInspectorQuery")).toHaveLength(1);
    await actAsync(() => r.rerender(view(2)));
    await waitFor(() => expect(hub.named("GraphInspectorQuery")).toHaveLength(2));
  });

  it("a read that fails is an error, never an empty node or a missing target", async () => {
    mount("card:hub", () => ({ errors: [{ message: "the hub is down" }] }));
    expect(await screen.findByText(/The node could not be read: the hub is down/)).toBeTruthy();
    expect(screen.queryByText(/matches no/)).toBeNull();
    expect(screen.queryByText(/0 edges/)).toBeNull();
  });

  it("a partial answer with an error is an error, not a missing node", async () => {
    mount("card:hub", () => ({ data: { graphNode: null }, errors: [{ message: "the store is down", extensions: { code: "INTERNAL" } }] }));
    expect(await screen.findByText(/The node could not be read: the store is down/)).toBeTruthy();
    expect(screen.queryByText(/not in the graph/)).toBeNull();
  });

  it("a fact shows its freshness and the stale reason", async () => {
    const fact = { fact: { stale: true, retired: false, staleReason: "source changed" } };
    mount("fact:f1", () => page({ ref: "fact:f1", total: 0, byKind: [], rows: [], node: fact }), { node: wn("fact:f1", fact) });
    expect(await screen.findByText("check")).toBeTruthy();
    expect(screen.getByText("source changed")).toBeTruthy();
  });

  it("shows the title, the kind word, the key and the work marker", async () => {
    const o = { work: true, label: "The hub card" };
    mount("card:hub", () => page({ ref: "card:hub", total: 0, byKind: [], rows: [], node: o }), { node: wn("card:hub", o) });
    expect(await screen.findByRole("heading", { name: "The hub card" })).toBeTruthy();
    expect(within(inspector()).getByText("card")).toBeTruthy();
    expect(within(inspector()).getByText("hub")).toBeTruthy();
    expect(within(inspector()).getByText("Work")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Copy" })).toBeTruthy();
  });

  it("Focus refocuses the graph on the node; the focus itself has no Focus button", async () => {
    const a = mount("card:hub", () => page({ ref: "card:hub", total: 0, byKind: [], rows: [] }));
    fireEvent.click(await screen.findByRole("button", { name: "Focus" }));
    expect(a.onFocus).toHaveBeenCalledWith("card:hub");
    a.unmount();
    mount("card:hub", () => page({ ref: "card:hub", total: 0, byKind: [], rows: [] }), { isFocus: true });
    await screen.findByText("0 edges");
    expect(screen.queryByRole("button", { name: "Focus" })).toBeNull();
  });

  it("a selected pile shows its type, its count and its first 12 members, and reads nothing", async () => {
    const members = Array.from({ length: 12 }, (_, i) => wn(`file:d${String(i + 1).padStart(2, "0")}`));
    const a = mount("pile:1:doc", () => ({ errors: [{ message: "must not be read" }] }), { node: null, pile: { type: "doc", count: 140, members } });
    expect(await screen.findByText("doc")).toBeTruthy();
    expect(screen.getByText("140 nodes in a pile")).toBeTruthy();
    expect(within(inspector()).getAllByRole("listitem")).toHaveLength(12);
    expect(screen.getByText("d12")).toBeTruthy();
    expect(a.hub.named("GraphInspectorQuery")).toHaveLength(0);
  });

  it("nothing selected says how to select", () => {
    render(<GraphInspector selected={null} node={null} pile={null} scope={scope} isFocus={false} onFocus={() => undefined} />);
    expect(screen.getByText("Select a node to see its edges")).toBeTruthy();
  });

  it("a new selection reads again and drops the old node's rows", async () => {
    const hub = fakeHub({
      GraphInspectorQuery: (v) => page({ ref: String(v.ref), total: 1, byKind: [{ kind: "links-to", count: 1 }], rows: [{ id: `e-${String(v.ref)}`, kind: "links-to", other: "doc:x" }] }),
    });
    const view = (ref: string) => (
      <hub.wrapper>
        <GraphInspector selected={ref} node={wn(ref)} pile={null} scope={scope} isFocus={false} onFocus={() => undefined} />
      </hub.wrapper>
    );
    const r = render(view("card:a"));
    await screen.findByRole("heading", { name: "a" });
    await actAsync(() => r.rerender(view("card:b")));
    await screen.findByRole("heading", { name: "b" });
    expect(hub.named("GraphInspectorQuery").map((c) => c.variables.ref)).toEqual(["card:a", "card:b"]);
  });
});

describe("GraphScreen inspector and search slots", () => {
  beforeEach(() => Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 }));
  const walkAnswer = (w: WalkData) => {
    const node = (n: WalkData["nodes"][number]) => ({ id: `gn:${n.ref}`, ...n, fact: n.fact ?? null, task: n.task ?? null });
    return {
      data: {
        graphWalk: {
          focus: node(w.nodes.find((n) => n.ref === w.focus)!),
          nodes: w.nodes.map(node),
          edges: w.edges,
          rules: w.rules,
          nodesCapped: w.nodesCapped,
          edgesTotal: w.edgesTotal,
          edgesCapped: w.edgesCapped,
          readAt: "2026-10-10T10:00:00Z",
        },
      },
    };
  };
  const waiting = { data: { waitingForMe: { totalCount: 0, pageInfo: { hasNextPage: false, endCursor: null }, edges: [] } } };

  function screenAt(at: string) {
    const hub = fakeHub({
      useGraphWalkQuery: () => walkAnswer(walkF(1)),
      WaitingIslandQuery: () => waiting,
      GraphInspectorQuery: (v) => page({ ref: String(v.ref), total: 0, byKind: [], rows: [] }),
      GraphSearchQuery: () => ({ data: { graphSearch: { capped: false, nodes: [gnode("card:A"), gnode("doc:other")] } } }),
    });
    navigate(at, true);
    const frame = (s: { left?: ReactNode; main: ReactNode; right?: ReactNode }) => (
      <div>
        {s.left}
        {s.main}
        {s.right}
      </div>
    );
    render(
      <hub.wrapper>
        <GraphScreen place={{ id: "graph", path: "/graph", label: "nav.graph", icon: "branches" }}>{frame}</GraphScreen>
      </hub.wrapper>,
    );
    return hub;
  }

  it("the selected node is read in the scope of the URL", async () => {
    const hub = screenAt("/graph?focus=task:F&depth=1&sel=card:A&project=DEMO");
    await screen.findByRole("heading", { name: "A" });
    expect(hub.named("GraphInspectorQuery")[0]!.variables).toMatchObject({ ref: "card:A", scope: { project: "DEMO", org: null } });
  });

  it("no sel in the URL: the inspector reads the focus (frame Graph: the selection starts on it)", async () => {
    const hub = screenAt("/graph?focus=task:F&depth=1");
    await waitFor(() => expect(hub.named("GraphInspectorQuery")[0]?.variables).toMatchObject({ ref: "task:F" }));
  });

  it("nothing selected: the inspector says how to select", async () => {
    screenAt("/graph");
    expect(await screen.findByText("Select a node to see its edges")).toBeTruthy();
  });

  it("Enter in the search focuses the first result and pushes the URL", async () => {
    const hub = screenAt("/graph?focus=task:F&depth=1");
    const box = await screen.findByRole("searchbox", { name: "Find a node" });
    fireEvent.change(box, { target: { value: "a" } });
    await waitFor(() => expect(hub.named("GraphSearchQuery")).toHaveLength(1));
    await waitFor(() => expect(box.closest("[data-search]")!.querySelector("button[data-result]")).not.toBeNull());
    const pushes = vi.spyOn(history, "pushState");
    fireEvent.keyDown(box, { key: "Enter" });
    expect(pushes).toHaveBeenCalledTimes(1);
    expect(parseGraphUrl(location$.get().split("?")[1] ?? "").focus).toBe("card:A");
    pushes.mockRestore();
  });

  it("plain keys typed in the search box are not the explorer's shortcuts", async () => {
    const hub = screenAt("/graph?focus=task:F&depth=1");
    const box = await screen.findByRole("searchbox", { name: "Find a node" });
    await waitFor(() => expect(hub.named("useGraphWalkQuery")).toHaveLength(1));
    box.focus();
    for (const key of ["r", "R", "2", "+", "f", "Backspace"]) fireEvent.keyDown(box, { key });
    await actAsync(() => undefined);
    expect(hub.named("useGraphWalkQuery")).toHaveLength(1);
    expect(parseGraphUrl(location$.get().split("?")[1] ?? "").depth).toBe(1);
  });

  it("Refresh (R) reads the selected node again", async () => {
    const hub = screenAt("/graph?focus=task:F&depth=1&sel=card:A");
    await screen.findByRole("heading", { name: "A" });
    expect(hub.named("GraphInspectorQuery")).toHaveLength(1);
    fireEvent.keyDown(document.body, { key: "r" });
    await waitFor(() => expect(hub.named("GraphInspectorQuery")).toHaveLength(2));
  });
});

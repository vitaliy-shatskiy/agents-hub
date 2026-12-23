// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { parseGraphUrl } from "@agentshub/core/graph/url";
import { we, wn } from "@agentshub/core/graph/testing/walks";
import type { WalkData } from "@agentshub/core/graph/view";
import { location$, navigate } from "../../routes";
import { changeBus } from "../../shell/changeBus";
import { session } from "../../state";
import { fakeHub } from "../fakeHub";
import { GraphSnippet } from "./GraphSnippet";

/** Every GraphNode is a Relay node: an id per ref. */
function answer(w: WalkData) {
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
}
const error = (message: string, code?: string) => ({ data: null, errors: [{ message, path: ["graphWalk"], ...(code ? { extensions: { code } } : {}) }] });
/** Runs pending answers and timers within `ms` on fake time, then hands the clock back (userEvent needs real
 * timers). */
const wait = async (ms = 30) => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
};
const here = () => parseGraphUrl(location$.get().split("?")[1] ?? "");
const none = "No links in the graph yet";

const walk = (): WalkData => ({
  focus: "task:DEMO-142",
  mode: "neighbourhood",
  depth: 1,
  nodes: [wn("task:DEMO-142", { task: { code: "DEMO-142", title: "Fix the build", status: "open", project: "DEMO", colourSlot: 3 } }), wn("file:build.md"), wn("task:DEMO-9"), wn("fact:f-1")],
  edges: [we("1", "task:DEMO-142", "file:build.md", "links-to"), we("2", "task:DEMO-9", "task:DEMO-142", "blocks"), we("3", "fact:f-1", "task:DEMO-142", "cites")],
  rules: [
    { kind: "links-to", direction: "BOTH" },
    { kind: "blocks", direction: "BOTH" },
    { kind: "cites", direction: "BOTH" },
  ],
  nodesCapped: false,
  edgesTotal: 3,
  edgesCapped: false,
});

let hub: ReturnType<typeof fakeHub>;
const mount = (props: Partial<Parameters<typeof GraphSnippet>[0]> = {}) => render(<GraphSnippet code="DEMO-142" project="DEMO" {...props} />, { wrapper: hub.wrapper });
const drawn = (root: HTMLElement) => waitFor(() => expect(root.querySelector(".ah-diagram")).not.toBeNull());

beforeEach(() => {
  navigate("/tasks", true);
  session.set("signedIn");
});
afterEach(() => {
  cleanup();
  navigate("/", true);
});

describe("the task card's graph snippet", () => {
  it("the snippet draws the focus and its neighbours", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => answer(walk()) });
    const view = mount();
    await drawn(view.container);
    const nodes = [...view.container.querySelectorAll<HTMLElement>(".ah-diagram [data-node]")].map((n) => n.dataset.node);
    expect(nodes.sort()).toEqual(["fact:f-1", "file:build.md", "task:DEMO-142", "task:DEMO-9"]);
    expect(view.container.querySelectorAll(".ah-diagram [data-edge]").length).toBeGreaterThan(0);
    expect(screen.queryByText(none)).toBeNull();
    expect(hub.named("useGraphWalkQuery")[0]!.variables).toMatchObject({ focus: "task:DEMO-142", mode: "NEIGHBOURHOOD", depth: 1 });
  });

  it("the snippet reads in the task's project scope", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => answer(walk()) });
    mount({ project: "DEMO" });
    await waitFor(() => expect(hub.named("useGraphWalkQuery")).toHaveLength(1));
    // The personal organisations and the task's own: never every organisation.
    expect(hub.named("useGraphWalkQuery")[0]!.variables.scope).toEqual({ project: "DEMO", org: null });
  });

  it("Open in graph navigates to /graph?focus=task:<code>&project=<project>", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => answer(walk()) });
    mount();
    fireEvent.click(await screen.findByRole("button", { name: "Open in graph" }));
    expect(location$.get().split("?")[0]).toBe("/graph");
    const u = here();
    expect([u.focus, u.project, u.mode, u.depth, u.org]).toEqual(["task:DEMO-142", "DEMO", "neighbourhood", 1, null]);
  });

  it("a click selects, a second click opens the explorer focused on that node in the same scope", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => answer(walk()) });
    const view = mount();
    await drawn(view.container);
    const node = () => view.container.querySelector<HTMLElement>('.ah-diagram [data-node="file:build.md"]')!;
    fireEvent.click(node());
    expect(location$.get()).toBe("/tasks");
    expect(node().getAttribute("aria-pressed")).toBe("true");
    fireEvent.click(node());
    expect(location$.get().split("?")[0]).toBe("/graph");
    const u = here();
    expect([u.focus, u.project, u.org]).toEqual(["file:build.md", "DEMO", null]);
  });

  it("a task with no graph node (NOT_FOUND for the exact node) shows the sentence", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => error("node task:DEMO-142 does not exist", "NOT_FOUND") });
    mount();
    await screen.findByText(none);
    expect(document.querySelector(".ah-diagram")).toBeNull();
  });

  it("every other error is an error line, never the sentence", async () => {
    for (const answerOf of [() => error("project GONE does not exist", "NOT_FOUND"), () => error("several work organisations: name a project", "REFUSED"), () => error("boom"), () => new Response("down", { status: 500 })]) {
      hub = fakeHub({ useGraphWalkQuery: answerOf });
      const view = mount();
      await waitFor(() => expect(view.container.textContent).toContain("could not be read"));
      expect(view.container.textContent).not.toContain(none);
      cleanup();
    }
  });

  it("a task whose node has no links shows the sentence", async () => {
    const lone: WalkData = { ...walk(), nodes: walk().nodes.slice(0, 1), edges: [], edgesTotal: 0 };
    hub = fakeHub({ useGraphWalkQuery: () => answer(lone) });
    mount();
    await screen.findByText(none);
  });

  it("with the graph off on the hub the whole section is hidden: no heading, no button, no error", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => error("the graph is not enabled on this hub (Graph:Enabled)", "REFUSED") });
    const view = mount();
    await waitFor(() => expect(hub.named("useGraphWalkQuery")).toHaveLength(1));
    await wait();
    expect(screen.queryByRole("region", { name: "Graph neighbours" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Open in graph" })).toBeNull();
    expect(view.container.textContent).toBe("");
  });

  it("another REFUSED answer is still an error line, not a hidden section", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => error("several work organisations: name a project", "REFUSED") });
    mount();
    await screen.findByText(/could not be read/);
    expect(screen.getByRole("button", { name: "Open in graph" })).toBeTruthy();
  });

  it("a graph change the snippet's read sees is drawn without a click", async () => {
    let more = false;
    hub = fakeHub({
      useGraphWalkQuery: () => {
        const w = walk();
        return answer(more ? { ...w, nodes: [...w.nodes, wn("file:new.md")], edges: [...w.edges, we("4", "task:DEMO-142", "file:new.md", "links-to")], edgesTotal: 4 } : w);
      },
    });
    const view = mount();
    await drawn(view.container);
    expect(view.container.querySelectorAll(".ah-diagram [data-node]")).toHaveLength(4);
    more = true;
    act(() => changeBus.emit({ seq: 1, truncated: false, entity: "graph-edge", entityId: 4, op: "insert", at: "2026-10-10T10:00:00Z", agent: null, session: null }));
    await waitFor(() => expect(view.container.querySelectorAll(".ah-diagram [data-node]")).toHaveLength(5), { timeout: 4000 });
    expect(hub.named("useGraphWalkQuery")).toHaveLength(2);
  });

  it("a sign-in after a failed read reads again", async () => {
    let fail = true;
    session.set("expired");
    hub = fakeHub({ useGraphWalkQuery: () => (fail ? new Response("no", { status: 401 }) : answer(walk())) });
    const view = mount();
    await waitFor(() => expect(view.container.textContent).toContain("could not be read"));
    fail = false;
    act(() => session.set("signedIn"));
    await drawn(view.container);
    expect(view.container.textContent).not.toContain("could not be read");
    expect(hub.named("useGraphWalkQuery")).toHaveLength(2);
  });

  it("the section is the card's graph neighbours, with the button in its header", async () => {
    hub = fakeHub({ useGraphWalkQuery: () => answer(walk()) });
    mount();
    const region = await screen.findByRole("region", { name: "Graph neighbours" });
    expect(within(region).getByRole("button", { name: "Open in graph" })).toBeTruthy();
  });
});

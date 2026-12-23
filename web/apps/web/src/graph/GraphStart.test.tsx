// @vitest-environment jsdom
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactNode } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { location$, navigate, placeOf } from "../routes";
import { fakeHub } from "../tasks/fakeHub";
import { GraphScreen } from "./GraphScreen";

vi.mock("../ui/diagram/measure", () => ({
  createPlateMeasurer: () => Promise.resolve((text: string) => text.length * 7),
}));

const node = (ref: string, label: string, title?: string) => {
  const at = ref.indexOf(":");
  const key = ref.slice(at + 1);
  return { id: ref, ref, kind: ref.slice(0, at), key, label, unresolved: false, task: title ? { code: key, title } : null };
};
const waiting = { data: { waitingForMe: { totalCount: 0, edges: [], pageInfo: { hasNextPage: false, endCursor: null } } } };

function openGraph(start: (variables: Record<string, unknown>) => unknown, at = "/graph") {
  const hub = fakeHub({ useGraphStartQuery: start, WaitingIslandQuery: () => waiting });
  navigate(at, true);
  const frame = (s: { left?: ReactNode; main: ReactNode }) => <div>{s.main}</div>;
  render(
    <hub.wrapper>
      <GraphScreen place={placeOf("/graph")}>{frame}</GraphScreen>
    </hub.wrapper>,
  );
  return hub;
}

// 1440 px: the left column with the node search starts collapsed.
beforeEach(() => Object.defineProperty(window, "innerWidth", { configurable: true, value: 1440 }));

describe("the Graph page before a node is chosen", () => {
  it("says what the page answers and offers real nodes; a click opens one in the graph, in the URL's scope", async () => {
    const hub = openGraph(() => ({ data: { graphStart: [node("task:DEMO-1", "DEMO-1", "Show the delivery date"), node("file:src/orders.cs", "orders.cs")] } }), "/graph?project=DEMO");

    expect(await screen.findByText(/what a task, file or type is connected to/)).toBeTruthy();
    const row = await screen.findByRole("button", { name: /Show the delivery date/ });
    expect(screen.getByRole("button", { name: /orders\.cs/ })).toBeTruthy();
    expect(hub.named("useGraphStartQuery").map((c) => c.variables)).toEqual([{ scope: { project: "DEMO", org: null } }]);
    await userEvent.click(row);

    expect(location$.get()).toBe("/graph?focus=task%3ADEMO-1&sel=task%3ADEMO-1&project=DEMO");
  });

  it.each(["click", "/"])("Find a node (%s) opens the collapsed left column with the cursor in its search", async (how) => {
    openGraph(() => ({ data: { graphStart: [node("task:DEMO-1", "DEMO-1")] } }));
    const button = await screen.findByRole("button", { name: /^Find a node/ });
    expect(screen.queryByRole("searchbox", { name: "Find a node" })).toBeNull();

    if (how === "click") await userEvent.click(button);
    else await userEvent.keyboard("/");

    expect(document.activeElement).toBe(screen.getByRole("searchbox", { name: "Find a node" }));
  });

  it("an empty graph is no 'choose a node': it says the graph is empty and what fills it", async () => {
    openGraph(() => ({ data: { graphStart: [] } }));

    expect(await screen.findByRole("heading", { name: "The graph is empty" })).toBeTruthy();
    expect(screen.getByText(/Add link on a task's card/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Find a node/ })).toBeNull();
  });

  it("empty in a project's scope: it names the scope, not the whole graph", async () => {
    openGraph(() => ({ data: { graphStart: [] } }), "/graph?project=DEMO");

    expect(await screen.findByRole("heading", { name: "The graph is empty in this scope" })).toBeTruthy();
  });

  it("Graph off: it says so with the command that turns it on", async () => {
    openGraph(() => ({ data: { graphStart: null } }));

    expect(await screen.findByRole("heading", { name: "The graph is not enabled on this hub" })).toBeTruthy();
    expect(screen.getByText(/aghub install --enable Graph --apply/)).toBeTruthy();
    expect(screen.getByText(/in an elevated terminal, in the directory of the Agents Hub checkout/)).toBeTruthy();
  });

  it("a failed read is an error with Retry, never an empty graph", async () => {
    let calls = 0;
    openGraph(() => (calls++ === 0 ? { errors: [{ message: "boom" }] } : { data: { graphStart: [] } }));

    await userEvent.click(await screen.findByRole("button", { name: "Retry" }));

    expect(await screen.findByRole("heading", { name: "The graph is empty" })).toBeTruthy();
  });

  it("with a node in the address nothing is asked for", async () => {
    const hub = openGraph(() => ({ data: { graphStart: [] } }), "/graph?focus=task:DEMO-1");

    await waitFor(() => expect(hub.named("useGraphWalkQuery")).toHaveLength(1));
    expect(hub.named("useGraphStartQuery")).toEqual([]);
  });
});

// @vitest-environment jsdom
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { location$, navigate } from "../routes";
import { session, useStore } from "../state";
import { fakeHub, type HubHandlers } from "../tasks/fakeHub";
import { Shell } from "./Shell";

const status = { version: "1.0", backup: { lastVerifiedAt: null, ok: true, error: null }, queue: { waiting: 0, rejected: 0 }, workers: [], eco: null, lastSeq: 0 };
const payments = "The order service reads payments in one transaction";

const tasks = (...nodes: [string, string][]) => ({ data: { tasks: { edges: nodes.map(([displayId, title]) => ({ node: { id: displayId, displayId, title } })) } } });
const facts = (...nodes: [string, string][]) => ({ data: { facts: { edges: nodes.map(([displayId, text]) => ({ node: { id: displayId, displayId, text } })) } } });
const node = (kind: string, key: string, label: string) => ({ id: `${kind}:${key}`, ref: `${kind}:${key}`, kind, key, label, unresolved: false, task: null });
const memoryOff = () => ({ errors: [{ message: "the memory is not enabled on this hub (Memory:Enabled)" }] });

function Site() {
  return <Shell location={useStore(location$)} />;
}

/** The site with its search open and `text` typed. */
async function search(at: string, text: string, handlers: HubHandlers) {
  const hub = fakeHub({
    ShellDataQuery: () => ({
      data: {
        viewer: { name: "owner", readOnlyUntil: null, agent: null, agentSession: null, linkMadeAt: null, linkMadeBy: null },
        hubStatus: status,
        agentUsageEnabled: false,
        projects: { edges: [], pageInfo: { hasNextPage: false } },
      },
    }),
    ShellDataStatusQuery: () => ({ data: { hubStatus: status } }),
    paletteTasksQuery: () => tasks(),
    paletteFactsQuery: () => facts(),
    ...handlers,
  });
  navigate(at, true);
  render(<Site />, { wrapper: hub.wrapper });
  await screen.findByRole("navigation", { name: "Tool windows" });
  fireEvent.keyDown(window, { key: "k", code: "KeyK", ctrlKey: true });
  await userEvent.click(await screen.findByRole("combobox"));
  await userEvent.paste(text);
  return hub;
}

const palette = () => within(screen.getByRole("dialog", { name: "Command palette" }));
const groups = () =>
  palette()
    .getAllByRole("group")
    .map((g) => [
      g.querySelector("header")?.textContent,
      ...within(g)
        .getAllByRole("menuitem")
        .map((i) => i.textContent),
    ]);

beforeEach(() => {
  window.matchMedia = vi.fn(() => ({ matches: false }) as MediaQueryList);
  session.set("unknown");
});

describe("the site search finds facts", () => {
  it("by words from the middle of the text, in the page's scope; Enter opens the fact in that scope", async () => {
    const hub = await search("/nowhere?project=WK&org=work", "payments in", { paletteFactsQuery: () => facts(["F-7", payments]) });

    await waitFor(() => expect(groups()).toEqual([["Facts", `F-7 ${payments}`]]));
    const asked = hub.named("paletteFactsQuery").at(-1)?.variables;
    expect(asked).toMatchObject({ filter: { text: "payments in", scope: { project: "WK" }, personal: false, includeRetired: false }, orderBy: "STALE_FIRST", first: 8 });
    await userEvent.keyboard("{ArrowDown}{Enter}");

    expect(location$.get()).toBe("/facts/F-7?project=WK&org=work");
  });

  it("nothing found: no Facts group", async () => {
    const hub = await search("/nowhere", "zebra", {});

    await waitFor(() => expect(hub.named("paletteFactsQuery")).toHaveLength(1));
    expect(await palette().findByText("Nothing matches")).toBeTruthy();
  });

  it("a hub with Memory off: no Facts group, the tasks and nodes still come", async () => {
    await search("/graph", "orders", {
      paletteTasksQuery: () => tasks(["DEMO-1", "orders page"]),
      paletteFactsQuery: memoryOff,
      paletteNodesQuery: () => ({ data: { graphSearch: { nodes: [node("file", "src/orders", "orders")] } } }),
    });

    await waitFor(() =>
      expect(groups()).toEqual([
        ["Tasks", "DEMO-1 orders page"],
        ["Open in the graph", "orders"],
      ]),
    );
  });

  it("tasks, then facts, then nodes; a fact listed under Facts is not listed again as a node", async () => {
    await search("/graph", "orders", {
      paletteTasksQuery: () => tasks(["DEMO-1", "orders page"]),
      paletteFactsQuery: () => facts(["F-7", "Of orders and payments"]),
      paletteNodesQuery: () => ({ data: { graphSearch: { nodes: [node("fact", "F-7", "Of orders and payments"), node("fact", "F-8", "orders"), node("file", "src/orders", "orders.cs")] } } }),
    });

    await waitFor(() =>
      expect(groups()).toEqual([
        ["Tasks", "DEMO-1 orders page"],
        ["Facts", "F-7 Of orders and payments"],
        ["Open in the graph", "orders", "orders.cs"],
      ]),
    );
  });

  it("a fact's id offers that fact once and asks for no text", async () => {
    const hub = await search("/graph", "F-7", { paletteNodesQuery: () => ({ data: { graphSearch: { nodes: [node("fact", "F-7", payments), node("file", "docs/F-7", "F-7")] } } }) });

    await waitFor(() =>
      expect(groups()).toEqual([
        ["Facts", "Open fact F-7"],
        ["Open in the graph", "F-7"],
      ]),
    );
    expect(hub.named("paletteFactsQuery")).toEqual([]);
  });
});

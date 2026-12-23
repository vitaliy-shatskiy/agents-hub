// @vitest-environment jsdom
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { location$, navigate } from "../routes";
import { CommandPalette } from "../shell/CommandPalette";
import { fakeHub } from "../tasks/fakeHub";
import { usePaletteNodes } from "./paletteNodes";

const noFacts: ReadonlySet<string> = new Set();

function Host({ shown = true }: { shown?: boolean }) {
  const [query, setQuery] = useState("");
  return <CommandPalette open onOpenChange={() => undefined} query={query} onQuery={setQuery} groups={[usePaletteNodes(query, shown, noFacts)]} />;
}

const nodes = [
  { id: "1", ref: "task:DEMO-1", kind: "task", key: "DEMO-1", label: "DEMO-1", unresolved: false, task: { code: "DEMO-1", title: "Show the delivery date" } },
  { id: "2", ref: "file:src/orders.cs", kind: "file", key: "src/orders.cs", label: "orders.cs", unresolved: false, task: null },
];
const answer = () => ({ data: { graphSearch: { nodes } } });

describe("the site search on the Graph page", () => {
  it("lists the graph's nodes and opens the picked one in the graph, keeping the page's mode and scope", async () => {
    navigate("/graph?focus=task:A-1&mode=i&project=DEMO", true);
    const hub = fakeHub({ paletteNodesQuery: answer });
    render(<Host />, { wrapper: hub.wrapper });

    await userEvent.type(await screen.findByRole("combobox"), "D");
    await waitFor(() => expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["DEMO-1 Show the delivery date", "orders.cs"]));
    expect(hub.named("paletteNodesQuery").at(-1)?.variables).toEqual({ text: "D", scope: { project: "DEMO", org: null } });
    await userEvent.keyboard("{Enter}");

    expect(location$.get()).toBe("/graph?focus=task%3ADEMO-1&mode=i&sel=task%3ADEMO-1&project=DEMO");
  });

  it("the nodes wait for the tasks' answer, so the first row and Enter do not depend on which read is faster", async () => {
    navigate("/graph", true);
    const hub = fakeHub({ paletteNodesQuery: answer });
    const view = render(<Host shown={false} />, { wrapper: hub.wrapper });
    await userEvent.type(await screen.findByRole("combobox"), "D");
    await waitFor(() => expect(hub.named("paletteNodesQuery")).toHaveLength(1));
    expect(screen.queryByText("orders.cs")).toBeNull();

    view.rerender(<Host shown />);

    expect(await screen.findByText("orders.cs")).toBeTruthy();
  });

  it("on any other page the graph is not asked", async () => {
    navigate("/tasks", true);
    const hub = fakeHub({ paletteNodesQuery: answer });
    render(<Host />, { wrapper: hub.wrapper });

    await userEvent.type(await screen.findByRole("combobox"), "D");

    expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["Nothing matches"]);
    expect(hub.named("paletteNodesQuery")).toEqual([]);
  });
});

// @vitest-environment jsdom
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { location$ } from "../routes";
import { CommandPalette } from "../shell/CommandPalette";
import { paletteCap } from "../shell/paletteSearch";
import { fakeHub } from "./fakeHub";
import { usePaletteTasks } from "./paletteTasks";

function Host() {
  const [query, setQuery] = useState("");
  const found = usePaletteTasks(query);
  return <CommandPalette open onOpenChange={() => undefined} query={query} onQuery={setQuery} groups={[{ title: "Go to", items: [] }, found]} />;
}

const task = (displayId: string, title: string) => ({ node: { displayId, title } });

describe("the palette's task search", () => {
  it("asks the hub's task filter with the typed text and lists what it found, a description match included", async () => {
    const hub = fakeHub({
      paletteTasksQuery: (v) => ({
        data: { tasks: { edges: (v.filter as { text: string }).text === "probe B7" ? [task("DEMO-1328", "probe b7"), task("DEMO-9", "the description holds it")] : [] } },
      }),
    });
    render(<Host />, { wrapper: hub.wrapper });
    await userEvent.type(await screen.findByRole("combobox"), "probe B7");
    await waitFor(() => expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["DEMO-1328 probe b7", "DEMO-9 the description holds it"]));
    expect(hub.named("paletteTasksQuery").at(-1)?.variables).toEqual({ filter: { text: "probe B7" }, first: paletteCap });
    await userEvent.keyboard("{Enter}");
    expect(location$.get()).toBe("/tasks/DEMO-1328");
  });

  it("a bare number lists the task the hub matched by its id", async () => {
    const hub = fakeHub({ paletteTasksQuery: (v) => ({ data: { tasks: { edges: (v.filter as { text: string }).text === "1328" ? [task("DEMO-1328", "probe b7")] : [] } } }) });
    render(<Host />, { wrapper: hub.wrapper });
    await userEvent.type(await screen.findByRole("combobox"), "1328");
    await waitFor(() => expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["DEMO-1328 probe b7"]));
  });

  it("an id no task has offers nothing: no Open row for DEMO-999", async () => {
    const hub = fakeHub({ paletteTasksQuery: () => ({ data: { tasks: { edges: [] } } }) });
    render(<Host />, { wrapper: hub.wrapper });
    await userEvent.type(await screen.findByRole("combobox"), "DEMO-999");
    await waitFor(() => expect(hub.named("paletteTasksQuery").length).toBeGreaterThan(0));
    expect(screen.queryAllByRole("menuitem").map((i) => i.textContent)).toEqual(["Nothing matches"]);
  });

  it("asks nothing for an empty text", async () => {
    const hub = fakeHub({});
    render(<Host />, { wrapper: hub.wrapper });
    await screen.findByRole("combobox");
    expect(hub.named("paletteTasksQuery")).toEqual([]);
    expect(screen.getByText("Nothing matches")).toBeTruthy();
  });
});

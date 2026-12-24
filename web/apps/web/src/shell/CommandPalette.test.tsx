// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { CommandPalette, type PaletteGroup } from "./CommandPalette";

function Host({ groups, initial = "" }: { groups: PaletteGroup[]; initial?: string }) {
  const [open, setOpen] = useState(true);
  const [query, setQuery] = useState(initial);
  return (
    <>
      <output data-testid="state">{`${open}|${query}`}</output>
      <button type="button" onClick={() => setOpen(true)}>
        reopen
      </button>
      <CommandPalette open={open} onOpenChange={setOpen} query={query} onQuery={setQuery} groups={groups} />
    </>
  );
}

const groups = (run = vi.fn()): PaletteGroup[] => [
  {
    title: "Go to",
    items: [
      { id: "go:tasks", label: "Tasks", icon: "task", kbd: "Alt+1", run },
      { id: "go:facts", label: "Facts", icon: "bookmark", run },
    ],
  },
  { title: "Projects", items: [{ id: "project:DEMO", label: "DemoSandbox", hint: "DEMO", icon: "project", run }] },
];

describe("CommandPalette", () => {
  it("typing filters by label; Enter runs the first match, clears the query and closes", async () => {
    const run = vi.fn();
    render(<Host groups={groups(run)} />);
    const input = await screen.findByRole("combobox");
    await userEvent.type(input, "fac");
    expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["Facts"]);
    await userEvent.keyboard("{Enter}");
    expect(run).toHaveBeenCalledTimes(1);
    expect(screen.getByTestId("state").textContent).toBe("false|");
  });

  it("Esc closes and the typed text stays for the next open (D120)", async () => {
    render(<Host groups={groups()} />);
    await userEvent.type(await screen.findByRole("combobox"), "draft");
    await userEvent.keyboard("{Escape}");
    expect(screen.getByTestId("state").textContent).toBe("false|draft");
    await userEvent.click(screen.getByRole("button", { name: "reopen" }));
    expect((await screen.findByRole<HTMLInputElement>("combobox")).value).toBe("draft");
  });

  it("the first click selects a row, a click on the selected row runs it", async () => {
    const run = vi.fn();
    render(<Host groups={groups(run)} />);
    const facts = (await screen.findAllByRole("menuitem")).find((i) => i.textContent === "Facts")!;
    await userEvent.click(facts);
    expect(run).not.toHaveBeenCalled();
    expect(facts.className).toContain("ah-palette__item--active");
    await userEvent.click(facts);
    expect(run).toHaveBeenCalledTimes(1);
    expect(screen.getByTestId("state").textContent).toBe("false|");
  });

  it("Enter runs the row clicked once; hovering another row changes nothing", async () => {
    const run = vi.fn();
    const g = groups();
    g[1]!.items[0]!.run = run;
    render(<Host groups={g} />);
    const rows = await screen.findAllByRole("menuitem");
    await userEvent.click(rows.find((i) => i.textContent === "DemoSandboxDEMO")!);
    const tasks = rows.find((i) => i.textContent?.startsWith("Tasks"))!;
    await userEvent.hover(tasks);
    expect(tasks.className).not.toContain("ah-palette__item--active");
    await userEvent.keyboard("{Enter}");
    expect(run).toHaveBeenCalledTimes(1);
  });

  // Kept text, or an answer of the hub that has just arrived: rows are listed and React Aria has marked none yet.
  it("Enter runs the first listed row when none is marked; with no text typed it runs nothing", async () => {
    const run = vi.fn();
    const g = groups();
    g[0]!.items[1]!.run = run;
    const { unmount } = render(<Host groups={g} initial="fac" />);
    const row = await screen.findByRole("menuitem");
    await userEvent.click(screen.getByRole("combobox"));
    expect(row.className).not.toContain("ah-palette__item--active");
    await userEvent.keyboard("{Enter}");
    expect(run).toHaveBeenCalledTimes(1);
    expect(screen.getByTestId("state").textContent).toBe("false|");
    unmount();

    const none = vi.fn();
    render(<Host groups={groups(none)} />);
    await userEvent.click(await screen.findByRole("combobox"));
    await userEvent.keyboard("{Enter}");
    expect(none).not.toHaveBeenCalled();
  });

  it("nothing matching says so", async () => {
    render(<Host groups={groups()} initial="zzz" />);
    expect(await screen.findByText("Nothing matches")).toBeTruthy();
  });
});

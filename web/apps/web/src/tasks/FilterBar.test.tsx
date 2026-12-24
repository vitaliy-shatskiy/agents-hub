// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { parseTasksUrl, savedViewFilter, tasksUrl, type TasksUrl } from "@agentshub/core/tasks/filter";
import { projectList } from "../shell/ProjectSwitcher";
import { FilterBar } from "./FilterBar";
import { forgetKeyboardLayout, readKeyboardLayout } from "../ui/shortcut";

let current = "";

function Host({ start = "", saved = false }: { start?: string; saved?: boolean }) {
  const [url, setUrl] = useState<TasksUrl>(() => ({ ...parseTasksUrl(start), saved: saved ? "ready" : null }));
  current = tasksUrl(url);
  return (
    <FilterBar
      url={url}
      filter={url.saved ? savedViewFilter(url.saved, url.filter, new Date()) : url.filter}
      setUrl={setUrl}
      options={{ types: ["bug", "task"], labels: ["by-agent", "a", "b", "c", "d", "e", "f", "g", "h"] }}
      scopeName="All projects"
    />
  );
}

beforeEach(() => {
  current = "";
  projectList.set({
    items: [
      { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
      { id: "P-SB", key: "SB", name: "sample-bench", colourSlot: 4, work: false, confirmed: true },
    ],
    capped: false,
  });
});

const addButton = () => screen.queryByRole("button", { name: "Filter" });
const panel = () => screen.getByRole("dialog");
const rowNames = () => [...panel().querySelectorAll<HTMLElement>(".ah-fbar__row .ah-menu__label")].map((e) => e.textContent);
const chips = () => [...document.querySelectorAll<HTMLElement>(".ah-fchip__main")].map((e) => e.textContent);

async function openField(name: string) {
  await userEvent.click(addButton()!);
  await userEvent.click(within(panel()).getByRole("button", { name: new RegExp(`^${name}`) }));
}

describe("FilterBar", () => {
  it("the scope chips are plain, the fields come in the bar's order, the panel opens with the focus in Find", async () => {
    render(<Host />);
    expect(screen.getByText("Project: All projects").closest("button")).toBeNull();
    expect(screen.getByText("Org: All").closest("button")).toBeNull();
    await userEvent.click(addButton()!);
    expect(rowNames()).toEqual(["Status", "Priority", "Type", "Labels", "Changed by", "Size", "Changed since"]);
    expect(document.activeElement).toBe(within(panel()).getByRole("textbox", { name: "Find a field" }));
    expect(panel().querySelector('[data-field="priority"] .ah-fbar__row-val')!.textContent).toBe("any");
  });

  it("Find narrows the fields; Down and Enter open one", async () => {
    render(<Host />);
    await userEvent.click(addButton()!);
    await userEvent.keyboard("s");
    expect(rowNames()).toEqual(["Status", "Labels", "Size", "Changed since"]);
    await userEvent.keyboard("{ArrowDown}{Enter}");
    expect(panel().querySelector(".ah-fbar__name")!.textContent).toBe("Labels");
  });

  it("nothing applies before Apply; Apply writes the URL and the chip says it", async () => {
    render(<Host />);
    await openField("Priority");
    await userEvent.click(screen.getByRole("checkbox", { name: "P0" }));
    await userEvent.click(screen.getByRole("checkbox", { name: "P1" }));
    expect(panel().querySelector(".ah-fbar__count")!.textContent).toBe("2 of 5");
    expect(current).toBe("");
    await userEvent.click(screen.getByRole("button", { name: /^Apply/ }));
    expect(current).toBe("?priority=P0&priority=P1");
    expect(chips()).toEqual(["Priority: P0, P1"]);
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("Enter applies a field", async () => {
    render(<Host />);
    await openField("Size");
    await userEvent.click(screen.getByRole("checkbox", { name: "S" }));
    await userEvent.keyboard("{Enter}");
    expect(current).toBe("?size=S");
  });

  it("Search tasks is the text filter: Enter applies it, no chip shows it, Esc clears it; / focuses it", async () => {
    render(<Host />);
    const search = screen.getByRole("searchbox", { name: "Search tasks" });
    await userEvent.click(search);
    await userEvent.keyboard("cache{Enter}");
    expect(current).toBe("?q=cache");
    expect(chips()).toEqual([]);
    await userEvent.keyboard("{Escape}");
    expect(current).toBe("");
    search.blur();
    await userEvent.keyboard("/");
    expect(document.activeElement).toBe(search);
    // On RU and UK layouts the US / key types "." and Shift+\ types "/": both focus the search. On a Latin layout "."
    // is a period.
    search.blur();
    fireEvent.keyDown(document.body, { key: ".", code: "Slash" });
    expect(document.activeElement).not.toBe(search);
    try {
      vi.stubGlobal("navigator", {
        keyboard: {
          getLayoutMap: () =>
            Promise.resolve(
              new Map([
                ["KeyA", "ф"],
                ["KeyE", "у"],
                ["KeyS", "ы"],
                ["KeyF", "а"],
              ]),
            ),
        },
      });
      await act(() => readKeyboardLayout());
      fireEvent.keyDown(document.body, { key: ".", code: "Slash" });
      expect(document.activeElement).toBe(search);
      search.blur();
      fireEvent.keyDown(document.body, { key: "/", code: "Backslash", shiftKey: true });
      expect(document.activeElement).toBe(search);
    } finally {
      vi.unstubAllGlobals();
      forgetKeyboardLayout();
    }
  });

  it("Search tasks keeps what is being typed across its own apply: a trailing space survives the pause", async () => {
    render(<Host />);
    const search = screen.getByRole<HTMLInputElement>("searchbox", { name: "Search tasks" });
    await userEvent.click(search);
    await userEvent.keyboard("fix ");
    // The pause applies the search: once it is in the URL the box must still hold the trailing space.
    await waitFor(() => expect(new URLSearchParams(current).get("q")).toBe("fix"));
    expect(search.value).toBe("fix ");
    await userEvent.keyboard("bug{Enter}");
    expect(search.value).toBe("fix bug");
    expect(new URLSearchParams(current).get("q")).toBe("fix bug");
  });

  it("Esc steps back from a field (dropping the draft), then closes; the focus returns to Filter", async () => {
    render(<Host />);
    await openField("Size");
    await userEvent.click(screen.getByRole("checkbox", { name: "S" }));
    await userEvent.keyboard("{Escape}");
    expect(rowNames()).toHaveLength(7);
    expect(current).toBe("");
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await waitFor(() => expect(document.activeElement).toBe(addButton()));
    expect(current).toBe("");
  });

  it("chip text: one or two values by name, three or more 'n of total'", () => {
    act(() => void render(<Host start="status=open&status=in_progress&size=S&size=M&size=L&type=bug&by=owner" />));
    expect(chips()).toEqual(["Status: open, in progress", "Type: bug", "Changed by: owner", "Size: 3 of 4"]);
  });

  it("a chip opens its field with its values checked; x and Delete remove it", async () => {
    render(<Host start="priority=P2&size=XS" />);
    await userEvent.click(screen.getByRole("button", { name: "Priority: P2" }));
    expect(screen.getByRole<HTMLInputElement>("checkbox", { name: "P2" }).checked).toBe(true);
    expect(screen.getByRole<HTMLInputElement>("checkbox", { name: "P0" }).checked).toBe(false);
    await userEvent.keyboard("{Escape}{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await userEvent.click(screen.getByRole("button", { name: "Remove the Priority filter" }));
    expect(current).toBe("?size=XS");
    screen.getByRole("button", { name: "Size: XS" }).focus();
    await userEvent.keyboard("{Delete}");
    expect(current).toBe("");
    expect(chips()).toEqual([]);
  });

  it("Filter goes when every field has a value", () => {
    act(() => void render(<Host start="status=all&priority=P0&type=bug&label=a&by=agent&size=S&since=2026-10-01&q=x" />));
    expect(chips()).toHaveLength(7);
    expect(addButton()).toBeNull();
  });

  it("Status: Clear brings back the live statuses; Changed by is a set of owner and agent", async () => {
    render(<Host start="status=done" />);
    await userEvent.click(screen.getByRole("button", { name: "Status: done" }));
    await userEvent.click(screen.getByRole("button", { name: "Clear" }));
    expect(current).toBe("");
    await openField("Changed by");
    await userEvent.click(screen.getByRole("checkbox", { name: "agent" }));
    await userEvent.click(screen.getByRole("button", { name: /^Apply/ }));
    expect(current).toBe("?by=agent");
  });

  it("Changed since is one of today, 3 days, 7 days", async () => {
    render(<Host />);
    await openField("Changed since");
    await userEvent.click(screen.getByRole("radio", { name: "3 days" }));
    await userEvent.click(screen.getByRole("button", { name: /^Apply/ }));
    expect(new URLSearchParams(current).get("since")).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(chips()).toEqual(["Changed since: 3 days"]);
  });

  it("Labels over eight values get Find a value", async () => {
    render(<Host />);
    await openField("Labels");
    await userEvent.type(screen.getByRole("textbox", { name: "Find a value" }), "by");
    expect(
      within(screen.getByRole("group", { name: "Labels" }))
        .getAllByRole("checkbox")
        .map((c) => c.getAttribute("aria-label")),
    ).toEqual(["by-agent"]);
  });

  it("a change drops the saved view and keeps what it showed as the filter", async () => {
    render(<Host saved />);
    await openField("Priority");
    await userEvent.click(screen.getByRole("checkbox", { name: "P1" }));
    await userEvent.click(screen.getByRole("button", { name: /^Apply/ }));
    expect(current).toBe("?status=all&priority=P1&ready=1");
  });

  it("grouping: none, status, project, type", async () => {
    render(<Host />);
    await userEvent.click(screen.getByRole("button", { name: "Group: none" }));
    const item = await screen.findByRole("menuitemradio", { name: "Project" });
    expect(screen.getAllByRole("menuitemradio").map((r) => r.textContent)).toEqual(["None", "Status", "Project", "Type"]);
    await userEvent.click(item);
    expect(current).toBe("?group=project");
    expect(screen.queryByRole("menu")).toBeNull();
  });
});

describe("the toolbar folds in the spec's order", () => {
  /** The line's width from what it shows, gaps left out. */
  function needed(bar: HTMLElement) {
    const fold = Number(bar.dataset.fold);
    let w = 60 + (fold >= 7 ? 0 : 80); // filterbar.css hides the List / Board words at fold 7 and 8.
    const search = bar.querySelector("[data-tsearch]")!;
    w += search.tagName === "BUTTON" ? 28 : search.classList.contains("ah-tsearch--narrow") ? 140 : 200;
    w += (bar.textContent.match(/Project: |Org: /g) ?? []).length * 120;
    w += bar.querySelectorAll(".ah-fchip").length * 120 + bar.querySelectorAll(".ah-fbar__folded").length * 90 + bar.querySelectorAll(".ah-fbar__add").length * 70;
    w += [...bar.querySelectorAll("button")].some((b) => b.textContent.startsWith("Group:")) ? 110 : 28;
    const add = bar.querySelector("[data-new]")!;
    w += add.hasAttribute("data-icon-only") ? 28 : add.querySelector("kbd") ? 160 : 110;
    return w;
  }
  const state = (bar: HTMLElement) => ({
    kbd: bar.querySelector("[data-new] kbd") !== null,
    scope: bar.textContent.includes("Project: "),
    chips: bar.querySelector(".ah-fchip") !== null,
    groupWords: [...bar.querySelectorAll("button")].some((b) => b.textContent.startsWith("Group:")),
    search200: bar.querySelector("[data-tsearch]:not(button):not(.ah-tsearch--narrow)") !== null,
    searchField: bar.querySelector("input[type=search]") !== null,
    newWords: !bar.querySelector("[data-new]")!.hasAttribute("data-icon-only"),
  });
  /** What each fold step takes away, in order. */
  const expected = (k: number) => ({ kbd: k < 1, scope: k < 2, chips: k < 3, groupWords: k < 4, search200: k < 5, searchField: k < 6, newWords: k < 8 });

  it.each([
    [1300, 0],
    [1250, 1],
    [1000, 2],
    [700, 3],
    [600, 4],
    [520, 5],
    [400, 6],
    [320, 7],
    [240, 8],
    [100, 8],
  ])("at %i px the line takes %i steps, each in its turn", (width, steps) => {
    const scroll = vi.spyOn(Element.prototype, "scrollWidth", "get").mockImplementation(function (this: Element) {
      return this.classList.contains("ah-fbar-row") ? needed(this as HTMLElement) : 0;
    });
    const client = vi.spyOn(Element.prototype, "clientWidth", "get").mockImplementation(function (this: Element) {
      return this.classList.contains("ah-fbar-row") ? width : 0;
    });
    try {
      const url = parseTasksUrl("priority=P0&size=S&type=bug");
      render(
        <FilterBar url={url} filter={url.filter} setUrl={() => undefined} options={{ types: ["bug"], labels: [] }} scopeName="All projects" start={<div className="ah-seg" />}>
          {(fold) => (
            <button type="button" data-new="" data-icon-only={fold >= 8 ? "" : undefined}>
              New task{fold < 1 && <kbd>Alt Insert</kbd>}
            </button>
          )}
        </FilterBar>,
      );
      const bar = screen.getByRole("toolbar");
      expect(bar.dataset.fold).toBe(String(steps));
      expect(state(bar)).toEqual(expected(steps));
    } finally {
      scroll.mockRestore();
      client.mockRestore();
    }
  });
});

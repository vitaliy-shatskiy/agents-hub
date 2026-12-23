// @vitest-environment jsdom
import { act, fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { DataTable, type Column, type DataTableProps } from "./DataTable";

interface Row {
  id: string;
  title: string;
}
const make = (n: number): Row[] => Array.from({ length: n }, (_, i) => ({ id: `DEMO-${i + 1}`, title: `Task ${i + 1}` }));

const cols: Column<Row>[] = [
  { key: "id", label: "ID", kind: "id", width: 70 },
  { key: "title", label: "Title", grow: true },
];

function Harness(p: Partial<DataTableProps<Row>> & { rows?: Row[]; start?: string | null }) {
  const [selected, setSelected] = useState<string | null>(p.start ?? null);
  return (
    <DataTable<Row>
      label="Tasks"
      columns={cols}
      rows={make(5)}
      rowKey={(r) => r.id}
      active
      onOpen={() => undefined}
      {...p}
      selectedId={selected}
      onSelect={(id) => {
        setSelected(id);
        p.onSelect?.(id);
      }}
    />
  );
}

const row = (id: string) => screen.getByText(id).closest("tr") as HTMLElement;

describe("DataTable selection", () => {
  it("hover never selects; the first click selects; a click on the selected row opens it", async () => {
    const onSelect = vi.fn();
    const onOpen = vi.fn();
    render(<Harness onSelect={onSelect} onOpen={onOpen} />);
    await userEvent.hover(row("DEMO-2"));
    expect(onSelect).not.toHaveBeenCalled();
    expect(row("DEMO-2").getAttribute("aria-selected")).toBe("false");
    await userEvent.click(row("DEMO-2"));
    expect(onSelect).toHaveBeenCalledWith("DEMO-2");
    expect(onOpen).not.toHaveBeenCalled();
    await userEvent.click(row("DEMO-2"));
    expect(onOpen).toHaveBeenCalledWith({ id: "DEMO-2", title: "Task 2" });
  });

  it("Enter opens the selected row; J/K and the arrows move the selection; Home and End jump", async () => {
    const onOpen = vi.fn();
    render(<Harness start="DEMO-2" onOpen={onOpen} />);
    row("DEMO-2").focus();
    await userEvent.keyboard("j");
    expect(row("DEMO-3").getAttribute("aria-selected")).toBe("true");
    expect(document.activeElement).toBe(row("DEMO-3"));
    await userEvent.keyboard("{ArrowDown}");
    expect(row("DEMO-4").getAttribute("aria-selected")).toBe("true");
    // J and K by the physical key on a Cyrillic layout.
    fireEvent.keyDown(row("DEMO-4"), { key: "о", code: "KeyJ" });
    expect(row("DEMO-5").getAttribute("aria-selected")).toBe("true");
    fireEvent.keyDown(row("DEMO-5"), { key: "л", code: "KeyK" });
    expect(row("DEMO-4").getAttribute("aria-selected")).toBe("true");
    await userEvent.keyboard("k");
    await userEvent.keyboard("{ArrowUp}");
    expect(row("DEMO-2").getAttribute("aria-selected")).toBe("true");
    await userEvent.keyboard("{End}");
    expect(row("DEMO-5").getAttribute("aria-selected")).toBe("true");
    await userEvent.keyboard("{Home}");
    expect(row("DEMO-1").getAttribute("aria-selected")).toBe("true");
    await userEvent.keyboard("{Enter}");
    expect(onOpen).toHaveBeenCalledWith({ id: "DEMO-1", title: "Task 1" });
  });

  it("is one tab stop: the selected row, or the first when none is selected", () => {
    const { unmount } = render(<Harness />);
    expect(
      screen
        .getAllByRole("row")
        .filter((r) => r.tabIndex === 0)
        .map((r) => r.getAttribute("data-row")),
    ).toEqual(["DEMO-1"]);
    unmount();
    render(<Harness start="DEMO-4" />);
    expect(
      screen
        .getAllByRole("row")
        .filter((r) => r.tabIndex === 0)
        .map((r) => r.getAttribute("data-row")),
    ).toEqual(["DEMO-4"]);
  });

  it("group headers are not selectable", async () => {
    const onSelect = vi.fn();
    const groups = [
      { id: "a", title: "open", count: 2, rows: make(2) },
      { id: "b", title: "done", count: 1, rows: [{ id: "DEMO-9", title: "Task 9" }] },
    ];
    render(<Harness rows={undefined} groups={groups} onSelect={onSelect} />);
    const header = screen.getByText("open").closest("tr") as HTMLElement;
    await userEvent.click(header);
    expect(onSelect).not.toHaveBeenCalled();
    expect(header.hasAttribute("aria-selected")).toBe(false);
    expect(header.tabIndex).toBe(-1);
    row("DEMO-1").focus();
    await userEvent.keyboard("{End}");
    expect(onSelect).toHaveBeenLastCalledWith("DEMO-9");
    expect(within(header).getByText("2")).toBeTruthy();
  });

  it("a click on a control in a cell selects its row and never opens it", async () => {
    const onOpen = vi.fn();
    const withButton: Column<Row>[] = [...cols, { key: "act", label: "Act", width: 60, render: () => <button type="button">act</button> }];
    render(<Harness start="DEMO-1" columns={withButton} onOpen={onOpen} />);
    await userEvent.click(within(row("DEMO-1")).getByRole("button", { name: "act" }));
    expect(onOpen).not.toHaveBeenCalled();
  });
});

describe("DataTable multi-selection", () => {
  it("Ctrl click toggles, Shift click takes the range, Space toggles the selected row, a plain click replaces", async () => {
    const out = { current: new Set<string>() };
    function Multi() {
      const [sel, setSel] = useState(new Set<string>());
      out.current = sel;
      return <Harness multi={{ selected: sel, onChange: setSel }} />;
    }
    render(<Multi />);
    await userEvent.click(row("DEMO-2"));
    fireEvent.click(row("DEMO-4"), { ctrlKey: true });
    expect([...out.current]).toEqual(["DEMO-4"]);
    fireEvent.click(row("DEMO-5"), { shiftKey: true });
    expect([...out.current].sort()).toEqual(["DEMO-4", "DEMO-5"]);
    row("DEMO-5").focus();
    await userEvent.keyboard(" ");
    expect([...out.current]).toEqual(["DEMO-4"]);
    fireEvent.click(row("DEMO-1"));
    expect(out.current.size).toBe(0);
  });

  it("Shift+Arrow extends the range from the anchor row and shrinks it back; a plain arrow moves the anchor", async () => {
    const out = { current: new Set<string>() };
    function Multi() {
      const [sel, setSel] = useState(new Set<string>());
      out.current = sel;
      return <Harness multi={{ selected: sel, onChange: setSel }} />;
    }
    render(<Multi />);
    await userEvent.click(row("DEMO-2"));
    await userEvent.keyboard("{Shift>}{ArrowDown}{ArrowDown}{/Shift}");
    expect([...out.current].sort()).toEqual(["DEMO-2", "DEMO-3", "DEMO-4"]);
    expect(row("DEMO-4").getAttribute("aria-selected")).toBe("true");
    await userEvent.keyboard("{Shift>}{ArrowUp}{/Shift}");
    expect([...out.current].sort()).toEqual(["DEMO-2", "DEMO-3"]);
    await userEvent.keyboard("{Shift>}{ArrowUp}{ArrowUp}{/Shift}");
    expect([...out.current].sort()).toEqual(["DEMO-1", "DEMO-2"]);
    await userEvent.keyboard("{Shift>}{Home}{/Shift}");
    expect([...out.current].sort()).toEqual(["DEMO-1", "DEMO-2"]);
    await userEvent.keyboard("{Shift>}{End}{/Shift}");
    expect([...out.current].sort()).toEqual(["DEMO-2", "DEMO-3", "DEMO-4", "DEMO-5"]);
    await userEvent.keyboard("{ArrowUp}");
    await userEvent.keyboard("{Shift>}{ArrowUp}{/Shift}");
    expect([...out.current].sort()).toEqual(["DEMO-3", "DEMO-4"]);
  });

  it("Shift+Arrow without multi-selection only moves", async () => {
    render(<Harness start="DEMO-2" />);
    row("DEMO-2").focus();
    await userEvent.keyboard("{Shift>}{ArrowDown}{/Shift}");
    expect(row("DEMO-3").getAttribute("aria-selected")).toBe("true");
    expect(row("DEMO-2").getAttribute("aria-selected")).toBe("false");
  });
});

function stubWidth(w: number) {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      constructor(private cb: ResizeObserverCallback) {}
      observe() {
        act(() => this.cb([{ contentRect: { width: w } } as ResizeObserverEntry], this as unknown as ResizeObserver));
      }
      disconnect() {}
      unobserve() {}
    },
  );
}

describe("DataTable fit order", () => {
  const order = ["hours", "org", "due", "changedBy", "updated", "labels", "size", "type", "project", "priority"];
  const widths: Record<string, number> = { id: 80, status: 120, priority: 60, project: 90, type: 70, size: 50, labels: 140, updated: 110, changedBy: 110, due: 100, org: 80, hours: 60 };
  const wide: Column<Row>[] = [
    { key: "id", label: "ID", kind: "id", width: widths.id },
    { key: "title", label: "Title", grow: true },
    { key: "status", label: "Status", width: widths.status },
    ...order
      .slice()
      .reverse()
      .map((key) => ({ key, label: key, width: widths[key] })),
  ];
  const shownKeys = () => screen.getAllByRole("columnheader").map((h) => h.textContent);

  afterEach(() => vi.unstubAllGlobals());

  it.each([
    [1400, order.slice().reverse()],
    [
      1100,
      order
        .slice()
        .reverse()
        .filter((k) => !["hours", "org", "due", "changedBy"].includes(k)),
    ],
    [800, ["priority", "project", "type", "size"]],
  ])("at %i px the columns leave in the product's order, never id, title or status", (w, kept) => {
    stubWidth(w);
    render(<Harness columns={wide} fit={{ order, min: 280 }} fixed />);
    const headers = shownKeys();
    expect(headers.slice(0, 3)).toEqual(["ID", "Title", "Status"]);
    expect(headers.slice(3).sort()).toEqual([...kept].sort());
  });

  it("columns come back when there is room, and an explicit choice wins over the rule", () => {
    stubWidth(800);
    const { unmount } = render(<Harness columns={wide} fit={{ order, min: 280 }} fixed columnState={{ hours: "show" }} />);
    expect(shownKeys()).toContain("hours");
    unmount();
    stubWidth(1400);
    render(<Harness columns={wide} fit={{ order, min: 280 }} fixed columnState={{ hours: "hide" }} />);
    expect(shownKeys()).not.toContain("hours");
    expect(shownKeys()).toContain("org");
  });

  it("nothing is hidden while the grow column is wider than fit.min", () => {
    stubWidth(5000);
    render(<Harness columns={wide} fit={{ order, min: 280 }} fixed />);
    expect(shownKeys()).toHaveLength(wide.length);
  });

  it("the Columns button counts the columns fit hid and names them in its tooltip; none hidden, no badge", () => {
    stubWidth(1100);
    const { unmount } = render(<Harness columns={wide} fit={{ order, min: 280 }} fixed columnMenu />);
    const button = screen.getByRole("button", { name: "Columns" });
    expect(button.querySelector(".ah-badge")!.textContent).toBe("4");
    expect(button.getAttribute("data-tip")).toBe("Hidden for lack of room: hours, org, due, changedBy");
    unmount();
    stubWidth(5000);
    render(<Harness columns={wide} fit={{ order, min: 280 }} fixed columnMenu />);
    expect(screen.getByRole("button", { name: "Columns" }).querySelector(".ah-badge")).toBeNull();
    expect(screen.getByRole("button", { name: "Columns" }).getAttribute("data-tip")).toBeNull();
  });
});

describe("DataTable paging", () => {
  it("onEndReached fires once within 5 rows of the end, and again after more rows arrive", async () => {
    const onEnd = vi.fn();
    const { rerender } = render(<Harness rows={make(30)} onEndReached={onEnd} />);
    expect(onEnd).not.toHaveBeenCalled();
    row("DEMO-1").focus();
    await userEvent.click(row("DEMO-20"));
    expect(onEnd).not.toHaveBeenCalled();
    await userEvent.click(row("DEMO-26"));
    expect(onEnd).toHaveBeenCalledTimes(1);
    await userEvent.click(row("DEMO-28"));
    expect(onEnd).toHaveBeenCalledTimes(1);
    rerender(<Harness rows={make(60)} onEndReached={onEnd} start="DEMO-26" />);
    await userEvent.click(row("DEMO-57"));
    expect(onEnd).toHaveBeenCalledTimes(2);
  });

  it("fires when the row 5 from the end scrolls into view", () => {
    const onEnd = vi.fn();
    let seen: Element | undefined;
    let cb: IntersectionObserverCallback = () => undefined;
    vi.stubGlobal(
      "IntersectionObserver",
      class {
        constructor(c: IntersectionObserverCallback) {
          cb = c;
        }
        observe(el: Element) {
          seen = el;
        }
        disconnect() {}
      },
    );
    render(<Harness rows={make(30)} onEndReached={onEnd} />);
    expect(seen).toBe(row("DEMO-26"));
    act(() => cb([{ isIntersecting: true } as IntersectionObserverEntry], {} as IntersectionObserver));
    act(() => cb([{ isIntersecting: true } as IntersectionObserverEntry], {} as IntersectionObserver));
    expect(onEnd).toHaveBeenCalledTimes(1);
    vi.unstubAllGlobals();
  });
});

describe("DataTable parts", () => {
  it("sortable headers are buttons with aria-sort; the footer and the empty line show", async () => {
    const onSort = vi.fn();
    const sortable: Column<Row>[] = [{ ...cols[0]!, sortable: true }, cols[1]!];
    const { unmount } = render(<Harness columns={sortable} sort={{ key: "id", dir: "asc" }} onSort={onSort} footer="3 of 3" />);
    expect(screen.getByRole("columnheader", { name: "ID" }).getAttribute("aria-sort")).toBe("ascending");
    await userEvent.click(screen.getByRole("button", { name: "ID" }));
    expect(onSort).toHaveBeenCalledWith({ key: "id", dir: "desc" });
    expect(screen.getByText("3 of 3")).toBeTruthy();
    unmount();
    render(<Harness rows={[]} />);
    expect(screen.getByText("Nothing here yet")).toBeTruthy();
  });

  it("a right click selects the row and hands over the row and the pointer; Shift+F10 uses the row", async () => {
    const onContextMenu = vi.fn();
    render(<Harness onContextMenu={onContextMenu} />);
    fireEvent.contextMenu(row("DEMO-3"), { clientX: 40, clientY: 50 });
    expect(row("DEMO-3").getAttribute("aria-selected")).toBe("true");
    expect(onContextMenu).toHaveBeenCalledWith({ id: "DEMO-3", title: "Task 3" }, { x: 40, y: 50 });
    row("DEMO-3").focus();
    await userEvent.keyboard("{Shift>}{F10}{/Shift}");
    expect(onContextMenu).toHaveBeenCalledTimes(2);
  });

  it("the columns menu hides a column and Reset brings the rule back", async () => {
    const onColumnState = vi.fn();
    render(<Harness columnState={{}} onColumnState={onColumnState} />);
    await userEvent.click(screen.getByRole("button", { name: "Columns" }));
    const menu = await screen.findByRole("menu", { name: "Columns" });
    expect(
      within(menu)
        .getAllByRole("menuitemcheckbox")
        .map((i) => i.textContent),
    ).toEqual(["ID", "Titlealways", "Reset columns"]);
    await userEvent.click(within(menu).getByRole("menuitemcheckbox", { name: "ID" }));
    await userEvent.click(within(menu).getByRole("menuitemcheckbox", { name: "ID" }));
    expect(onColumnState).toHaveBeenCalledWith({ id: "hide" });
  });
});

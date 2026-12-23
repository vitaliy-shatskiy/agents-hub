// @vitest-environment jsdom
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { DataTable, type Column } from "./DataTable";

interface Row {
  id: string;
  title: string;
  kind: string;
  owner: string;
}
const rows: Row[] = [
  { id: "DEMO-1", title: "First", kind: "bug", owner: "main" },
  { id: "DEMO-2", title: "Second", kind: "task", owner: "hub" },
];
const cols: Column<Row>[] = [
  { key: "id", label: "ID", kind: "id", width: 70, locked: true, always: true },
  { key: "title", label: "Title", grow: true },
  { key: "kind", label: "Kind", width: 100, sortable: true },
  { key: "owner", label: "Owner", width: 120, defaultHidden: true },
];
const key = "aghub.layout.v1.test.table";

function Harness(p: { onOpen?: (r: Row) => void; openButton?: boolean; columns?: Column<Row>[] }) {
  const [selected, setSelected] = useState<string | null>(null);
  return (
    <DataTable<Row>
      label="Rows"
      columns={p.columns ?? cols}
      onSort={() => undefined}
      rows={rows}
      rowKey={(r) => r.id}
      active
      fixed
      selectedId={selected}
      onSelect={setSelected}
      onOpen={p.onOpen ?? (() => undefined)}
      layoutKey="test.table"
      openButton={p.openButton}
    />
  );
}

const headers = () => [...document.querySelectorAll("thead th[data-col]")].map((th) => th.querySelector(".ah-th__label")?.textContent ?? "");
const th = (name: string) => [...document.querySelectorAll<HTMLElement>("thead th[data-col]")].find((x) => x.querySelector(".ah-th__label")?.textContent === name)!;
const headBtn = (name: string) => th(name).querySelector<HTMLElement>(".ah-th__btn")!;
const handle = (name: string) => screen.getByRole("separator", { name: `Resize ${name}` });
const stored = () => JSON.parse(localStorage.getItem(key) ?? "null") as { w?: unknown; order?: unknown; cols?: unknown };
/** A menu row: the first click selects it, a second acts. */
async function pick(column: string, item: string) {
  const user = userEvent.setup();
  headBtn(column).focus();
  await user.keyboard("{Shift>}{F10}{/Shift}");
  const menu = await screen.findByRole("menu");
  const row = within(menu).getByRole("menuitem", { name: new RegExp(item) });
  await user.click(row);
  if (screen.queryByRole("menu")) await user.click(within(screen.getByRole("menu")).getByRole("menuitem", { name: new RegExp(item) }));
}

describe("DataTable layout kept per browser", () => {
  it("Resize column (header menu): arrows by 8, Shift by 32, Home the minimum, Esc restores; stored as { w }", async () => {
    localStorage.clear();
    render(<Harness />);
    expect(th("Kind").style.width).toBe("100px");
    await pick("Kind", "Resize column");
    expect(document.activeElement).toBe(handle("Kind"));
    fireEvent.keyDown(handle("Kind"), { key: "ArrowRight" });
    expect(th("Kind").style.width).toBe("108px");
    expect(stored().w).toEqual({ kind: 108 });
    fireEvent.keyDown(handle("Kind"), { key: "ArrowRight", shiftKey: true });
    expect(th("Kind").style.width).toBe("140px");
    fireEvent.keyDown(handle("Kind"), { key: "Home" });
    expect(th("Kind").style.width).toBe("48px");
    fireEvent.keyDown(handle("Kind"), { key: "Escape" });
    expect(th("Kind").style.width).toBe("100px");
    expect(localStorage.getItem(key)).toBeNull();
  });

  it("an edge is out of the tab order until Resize column; a pointer drag resizes; the growing column has no edge", () => {
    localStorage.clear();
    render(<Harness />);
    expect(handle("Kind").tabIndex).toBe(-1);
    expect(screen.queryByRole("separator", { name: "Resize Title" })).toBeNull();
    fireEvent.pointerDown(handle("ID"), { clientX: 100, pointerId: 1, button: 0 });
    fireEvent.pointerMove(window, { clientX: 140, pointerId: 1, buttons: 1 });
    expect(th("ID").style.width).toBe("110px");
    expect(localStorage.getItem(key)).toBeNull();
    fireEvent.pointerUp(window, { clientX: 140, pointerId: 1 });
    expect(stored().w).toEqual({ id: 110 });
  });

  it("a lost pointerup (a move with no button down) ends the drag: later moves change nothing", () => {
    localStorage.clear();
    render(<Harness />);
    fireEvent.pointerDown(handle("Kind"), { clientX: 100, pointerId: 1, button: 0 });
    fireEvent.pointerMove(window, { clientX: 120, pointerId: 1, buttons: 1 });
    fireEvent.pointerMove(window, { clientX: 160, pointerId: 1, buttons: 0 });
    expect(document.documentElement.classList.contains("ah-resizing")).toBe(false);
    expect(stored().w).toEqual({ kind: 120 });
    fireEvent.pointerMove(window, { clientX: 200, pointerId: 1, buttons: 1 });
    expect(th("Kind").style.width).toBe("120px");
  });

  it("Fit to content measures the whole label (a DOM Range, not the cut box) plus the sort arrow, and the cells", async () => {
    localStorage.clear();
    const proto = Range.prototype as unknown as { getBoundingClientRect?: () => DOMRect };
    const had = proto.getBoundingClientRect;
    proto.getBoundingClientRect = function (this: Range) {
      const el = this.startContainer as HTMLElement;
      return { width: el.classList?.contains("ah-th__label") ? 150 : 40 } as DOMRect;
    };
    try {
      render(<Harness />);
      await pick("Kind", "Fit to content");
      // 150 label + 4 gap + 12 arrow + 24.
      expect(th("Kind").style.width).toBe("190px");
    } finally {
      proto.getBoundingClientRect = had;
    }
  });

  it("Move left / Move right (header menu) reorder and store the order; the locked first column never moves", async () => {
    localStorage.clear();
    render(<Harness />);
    expect(headers()).toEqual(["ID", "Title", "Kind"]);
    await pick("Kind", "Move left");
    expect(headers()).toEqual(["ID", "Kind", "Title"]);
    expect(stored().order).toEqual(["kind", "title", "owner"]);
    await pick("Kind", "Move right");
    expect(headers()).toEqual(["ID", "Title", "Kind"]);
    expect(localStorage.getItem(key)).toBeNull();
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "Columns" }));
    const menu = await screen.findByRole("menu", { name: "Columns" });
    expect(
      within(menu)
        .getByRole("menuitemcheckbox", { name: /Reset columns/ })
        .getAttribute("aria-disabled"),
    ).toBe("true");
  });

  it("the header row is one tab stop: Left / Right move along it, and Right from the last header reaches the Columns button", async () => {
    localStorage.clear();
    render(<Harness />);
    const columns = screen.getByRole("button", { name: "Columns" });
    expect(headBtn("ID").tabIndex).toBe(0);
    expect(headBtn("Kind").tabIndex).toBe(-1);
    expect(columns.tabIndex).toBe(-1);
    fireEvent.keyDown(headBtn("ID"), { key: "ArrowRight" });
    expect(headBtn("Title").tabIndex).toBe(0);
    expect(headBtn("ID").tabIndex).toBe(-1);
    fireEvent.keyDown(headBtn("Title"), { key: "ArrowRight" });
    fireEvent.keyDown(headBtn("Kind"), { key: "ArrowRight" });
    await waitFor(() => expect(document.activeElement).toBe(columns));
    expect(columns.tabIndex).toBe(0);
    expect(headBtn("Kind").tabIndex).toBe(-1);
    fireEvent.keyDown(columns, { key: "ArrowLeft" });
    await waitFor(() => expect(document.activeElement).toBe(headBtn("Kind")));
    expect(columns.tabIndex).toBe(-1);
  });

  it("only ID and the growing column are always: a stored hide of them is ignored; a locked column can be hidden and the next one then moves", async () => {
    localStorage.clear();
    const withState: Column<Row>[] = [cols[0]!, { key: "state", label: "State", width: 80, locked: true }, cols[1]!, cols[2]!];
    localStorage.setItem(key, JSON.stringify({ cols: { id: "hide", title: "hide", state: "hide" } }));
    render(<Harness columns={withState} />);
    expect(headers()).toEqual(["ID", "Title", "Kind"]);
    const user = userEvent.setup();
    await user.click(screen.getByRole("button", { name: "Columns" }));
    const menu = await screen.findByRole("menu", { name: "Columns" });
    expect(
      within(menu)
        .getAllByRole("menuitemcheckbox")
        .map((i) => i.textContent),
    ).toEqual(["IDalways", "State", "Titlealways", "Kind", "Reset columns"]);
    await user.keyboard("{Escape}");
    // With State hidden, Title is the first movable column.
    expect(th("Title").className).toContain("ah-th--movable");
    expect(th("ID").className).not.toContain("ah-th--movable");
  });

  it("a stored layout ({ w, order, cols }) comes back on the next mount; stored columns that no longer exist are ignored", () => {
    localStorage.clear();
    localStorage.setItem(key, JSON.stringify({ w: { kind: 140, gone: 99 }, order: ["kind", "gone", "title"], cols: { owner: "show", gone: "hide" } }));
    render(<Harness />);
    // ID is locked first; "owner" is not in the stored order, so it keeps its default place right after "kind".
    expect(headers()).toEqual(["ID", "Kind", "Owner", "Title"]);
    expect(th("Kind").style.width).toBe("140px");
  });

  it("corrupted stored JSON falls back to the defaults without a crash", () => {
    localStorage.clear();
    localStorage.setItem(key, "{oops");
    render(<Harness />);
    expect(headers()).toEqual(["ID", "Title", "Kind"]);
    expect(th("Kind").style.width).toBe("100px");
  });

  it("the first table mounted in a page drops the first key format", async () => {
    localStorage.clear();
    localStorage.setItem("agents-hub.layout.test.table", JSON.stringify({ widths: { kind: 150 } }));
    // A fresh module graph: a page that has not read a layout yet.
    vi.resetModules();
    const [{ createElement }, rtl, { DataTable: Fresh }] = await Promise.all([import("react"), import("@testing-library/react"), import("./DataTable")]);
    const view = rtl.render(
      createElement(Fresh<Row>, { label: "Rows", columns: cols, rows, rowKey: (r: Row) => r.id, active: true, fixed: true, selectedId: null, onSelect: () => undefined, onOpen: () => undefined, layoutKey: "test.table" }),
    );
    expect(localStorage.getItem("agents-hub.layout.test.table")).toBeNull();
    view.unmount();
  });

  it("a hidden-by-default column comes back from the columns menu; Reset columns restores the defaults", async () => {
    localStorage.clear();
    const user = userEvent.setup();
    localStorage.setItem(key, JSON.stringify({ w: { kind: 150 }, order: ["kind", "title"] }));
    render(<Harness />);
    await user.click(screen.getByRole("button", { name: "Columns" }));
    const menu = await screen.findByRole("menu", { name: "Columns" });
    expect(
      within(menu)
        .getAllByRole("menuitemcheckbox")
        .map((i) => i.textContent),
    ).toEqual(["IDalways", "Kind", "Owner", "Titlealways", "Reset columns"]);
    await user.click(within(menu).getByRole("menuitemcheckbox", { name: /Owner/ }));
    await user.click(within(menu).getByRole("menuitemcheckbox", { name: /Owner/ }));
    expect(headers()).toContain("Owner");
    expect(stored().cols).toEqual({ owner: "show" });
    await user.click(within(menu).getByRole("menuitemcheckbox", { name: /Reset columns/ }));
    await user.click(within(menu).getByRole("menuitemcheckbox", { name: /Reset columns/ }));
    expect(headers()).toEqual(["ID", "Title", "Kind"]);
    expect(localStorage.getItem(key)).toBeNull();
  });

  it("the Open button sits in the end cell, names its row and opens it with one click", () => {
    localStorage.clear();
    const onOpen = vi.fn();
    render(<Harness onOpen={onOpen} openButton />);
    const row = screen.getByText("DEMO-2").closest("tr")!;
    const open = within(row).getByRole("button", { name: "Open DEMO-2" });
    expect(open.closest("td")!.className).toBe("ah-table__end");
    expect(open.getAttribute("title")).toBe("Open (Enter)");
    fireEvent.click(open);
    expect(onOpen).toHaveBeenCalledWith(rows[1]);
  });
});

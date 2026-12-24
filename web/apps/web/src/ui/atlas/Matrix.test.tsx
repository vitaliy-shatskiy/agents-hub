// @vitest-environment jsdom
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Icon } from "../ui";
import { Matrix, MatrixCell, type MatrixCellSpec, type MatrixHeader, type MatrixProps } from "./Matrix";

type H = string | MatrixHeader;
const rows = ["Core", "Hub", "Web"];
const cols = ["Core", "Hub", "Web"];

const cellAt = (c: HTMLElement, r: number, k: number) => c.querySelector<HTMLElement>(`[data-cell="${r},${k}"]`)!;

function setup(props: Partial<MatrixProps> = {}) {
  return render(<Matrix label="Dependencies" rows={rows} cols={cols} {...props} />);
}

describe("Matrix", () => {
  it("is a table named by its label, with the corner, a column header per column and a row header per row", () => {
    const { container } = setup({ corner: "uses" });
    expect(screen.getByRole("table", { name: "Dependencies" })).toBeTruthy();
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual(cols);
    expect(screen.getAllByRole("rowheader").map((h) => h.textContent)).toEqual(rows);
    expect(container.querySelector(".ah-matrix__corner")!.textContent).toBe("uses");
    expect(screen.getAllByRole("row")).toHaveLength(1 + rows.length);
    expect(container.querySelectorAll("[data-cell]")).toHaveLength(9);
  });

  it("sticky pins the headers; colHeaders vertical turns the column names; the plain matrix does neither", () => {
    const a = setup({ sticky: true, colHeaders: "vertical" });
    const root = screen.getByRole("table");
    expect(root.className).toContain("ah-matrix--sticky");
    expect(root.className).toContain("ah-matrix--vcols");
    expect(root.style.gridTemplateColumns).toBe("max-content repeat(3, var(--size-row-table))");
    a.unmount();
    setup();
    const plain = screen.getByRole("table");
    expect(plain.className).not.toContain("ah-matrix--sticky");
    expect(plain.className).not.toContain("ah-matrix--vcols");
    expect(plain.style.gridTemplateColumns).toBe("auto repeat(3, minmax(var(--size-row-table), auto))");
  });

  it("a cell draws its icon at 12 px: checkmark for a reference, unrelated for a test-only one", () => {
    const cell = (r: H, c: H): MatrixCellSpec | null => (r === "Hub" && c === "Core" ? { icon: "checkmark" } : r === "Web" && c === "Hub" ? { icon: "unrelated" } : null);
    const { container } = setup({ cell });
    const check = cellAt(container, 1, 0);
    const tests = cellAt(container, 2, 1);
    expect(check.innerHTML).toBe(render(<Icon name="checkmark" size={12} />).container.innerHTML);
    expect(tests.innerHTML).toBe(render(<Icon name="unrelated" size={12} />).container.innerHTML);
    expect(check.innerHTML).not.toBe(tests.innerHTML);
  });

  it("an error cell (a cycle) and a warning cell (a version conflict) carry their tone and their icon", () => {
    const cell = (r: H, c: H): MatrixCellSpec | null => (r === "Core" && c === "Hub" ? { icon: "exception", tone: "error" } : r === "Hub" && c === "Core" ? { icon: "warning", tone: "warning", value: "9.0 / 8.0" } : null);
    const { container } = setup({ cell });
    expect(cellAt(container, 0, 1).className).toContain("ah-cell--error");
    expect(cellAt(container, 0, 1).querySelector("svg")).toBeTruthy();
    expect(cellAt(container, 1, 0).className).toContain("ah-cell--warning");
    expect(cellAt(container, 1, 0).querySelector("svg")).toBeTruthy();
    expect(cellAt(container, 1, 1).className).not.toMatch(/ah-cell--(error|warning)/);
  });

  it("a header takes the version as its quiet mono note, a marker as its end, a tone and a planned dash", () => {
    const heads = [
      { label: "Newtonsoft.Json", note: "13.0.3" },
      { label: "Serilog", note: "4.0.0", tone: "warning" as const, end: <i data-testid="mark" /> },
      { label: "Cycle", tone: "error" as const, planned: true, title: "A cycle" },
    ];
    render(<Matrix label="Packages" rows={["A"]} cols={heads} />);
    const [a, b, c] = screen.getAllByRole("columnheader");
    expect(a!.querySelector(".ah-matrix__text")!.textContent).toBe("Newtonsoft.Json");
    expect(a!.querySelector(".ah-matrix__note")!.textContent).toBe("13.0.3");
    expect(b!.className).toContain("ah-matrix__head--warning");
    expect(within(b!).getByTestId("mark").parentElement!.className).toBe("ah-matrix__end");
    expect(c!.className).toContain("ah-matrix__head--error");
    expect(c!.className).toContain("ah-matrix__head--planned");
    expect(c!.getAttribute("title")).toBe("A cycle");
    expect(c!.querySelector(".ah-matrix__note")).toBeNull();
  });

  describe("selection", () => {
    it("the first click selects: a click calls onCellClick with the cell, hovering alone does not", async () => {
      const onCellClick = vi.fn();
      const { container } = setup({ onCellClick, cell: () => ({ value: 1 }) });
      await userEvent.hover(cellAt(container, 1, 2));
      expect(onCellClick).not.toHaveBeenCalled();
      await userEvent.click(cellAt(container, 1, 2));
      expect(onCellClick).toHaveBeenCalledTimes(1);
      expect(onCellClick).toHaveBeenCalledWith(1, 2);
    });

    it("an inert cell takes no click; without onCellClick the cells are not buttons", async () => {
      const onCellClick = vi.fn();
      const a = setup({ onCellClick, cell: (_r, _c, i, j) => ({ value: 1, inert: i === j }) });
      await userEvent.click(cellAt(a.container, 1, 1));
      expect(onCellClick).not.toHaveBeenCalled();
      expect(cellAt(a.container, 1, 1).tagName).toBe("SPAN");
      a.unmount();
      const b = setup({ cell: () => ({ value: 1 }) });
      // The cells carry role="cell", so a role query for buttons would pass anyway: look at the elements.
      expect(b.container.querySelector("button")).toBeNull();
      expect(cellAt(b.container, 0, 0).tagName).toBe("SPAN");
    });

    it("the selected cell is pressed and ringed; its row and its column stay lit, every other cell is dimmed", () => {
      const { container } = setup({ onCellClick: () => {}, selected: { row: 1, col: 2 }, cell: () => ({ value: 1 }) });
      const sel = cellAt(container, 1, 2);
      expect(sel.getAttribute("aria-pressed")).toBe("true");
      expect(sel.className).toContain("ah-cell--selected");
      const dimmed: string[] = [];
      container.querySelectorAll<HTMLElement>("[data-cell]").forEach((el) => {
        if (el.className.includes("ah-cell--dimmed")) dimmed.push(el.dataset.cell!);
      });
      expect(dimmed.sort()).toEqual(["0,0", "0,1", "2,0", "2,1"]);
      expect(cellAt(container, 1, 0).className).not.toContain("ah-cell--dimmed");
      expect(cellAt(container, 0, 2).className).not.toContain("ah-cell--dimmed");
      expect(cellAt(container, 0, 0).getAttribute("aria-pressed")).toBe("false");
    });

    it("a selected row alone keeps that row lit, a selected column that column; no selection dims nothing", () => {
      const a = setup({ selected: { row: 0 }, cell: () => ({ value: 1 }) });
      expect([...a.container.querySelectorAll<HTMLElement>(".ah-cell--dimmed")].map((e) => e.dataset.cell?.split(",")[0])).toEqual(["1", "1", "1", "2", "2", "2"]);
      a.unmount();
      const b = setup({ selected: { col: 1 }, cell: () => ({ value: 1 }) });
      expect([...b.container.querySelectorAll<HTMLElement>(".ah-cell--dimmed")].map((e) => e.dataset.cell?.split(",")[1])).toEqual(["0", "2", "0", "2", "0", "2"]);
      b.unmount();
      const c = setup({ selected: null, cell: () => ({ value: 1 }) });
      expect(c.container.querySelectorAll(".ah-cell--dimmed")).toHaveLength(0);
    });

    it("a header is a button with onRowClick / onColClick; the selected row's header is marked", async () => {
      const onRowClick = vi.fn();
      const onColClick = vi.fn();
      setup({ onRowClick, onColClick, selected: { row: 2 } });
      await userEvent.click(screen.getAllByRole("rowheader")[1]!);
      expect(onRowClick).toHaveBeenCalledWith(1);
      await userEvent.click(screen.getAllByRole("columnheader")[2]!);
      expect(onColClick).toHaveBeenCalledWith(2);
      const rowheads = screen.getAllByRole("rowheader");
      expect(rowheads.map((h) => h.getAttribute("aria-pressed"))).toEqual(["false", "false", "true"]);
      expect(rowheads[2]!.className).toContain("ah-matrix__head--selected");
    });
  });

  describe("headers: one tab stop, a whole name", () => {
    const heads = (c: HTMLElement) => [...c.querySelectorAll<HTMLElement>("[role='columnheader'], [role='rowheader']")];
    const stops = (c: HTMLElement) =>
      heads(c)
        .filter((h) => h.tabIndex === 0)
        .map((h) => h.dataset.head);

    it("the headers are one tab stop that moves with the focus: the arrows walk the column headers and the row headers, Down from a column goes to the rows", async () => {
      const { container } = setup({ onRowClick: () => {}, onColClick: () => {} });
      expect(stops(container)).toEqual(["col,0"]);
      expect(heads(container).filter((h) => h.tabIndex !== 0 && h.tabIndex !== -1)).toEqual([]);
      const head = (at: string) => container.querySelector<HTMLElement>(`[data-head="${at}"]`)!;
      head("col,0").focus();
      await userEvent.keyboard("{ArrowRight}");
      expect(document.activeElement).toBe(head("col,1"));
      expect(stops(container)).toEqual(["col,1"]);
      await userEvent.keyboard("{ArrowRight}{ArrowRight}");
      expect(document.activeElement).toBe(head("col,2"));
      await userEvent.keyboard("{ArrowDown}");
      expect(document.activeElement).toBe(head("row,0"));
      await userEvent.keyboard("{ArrowDown}{ArrowDown}{ArrowDown}");
      expect(document.activeElement).toBe(head("row,2"));
      expect(stops(container)).toEqual(["row,2"]);
      await userEvent.keyboard("{ArrowUp}{ArrowUp}{ArrowUp}");
      expect(document.activeElement).toBe(head("col,0"));
    });

    it("the selected header line is the stop; headers that take no click are no stop at all", () => {
      const a = setup({ onRowClick: () => {}, onColClick: () => {}, selected: { row: 2 } });
      expect(stops(a.container)).toEqual(["row,2"]);
      a.unmount();
      const b = setup({ onRowClick: () => {} });
      expect(stops(b.container)).toEqual(["row,0"]);
      b.unmount();
      expect(stops(setup().container)).toEqual([]);
    });

    it("a header whose label is cut says its whole name: `name` is its accessible name", () => {
      const { container } = setup({ cols: [{ label: "...Hub.Modules.Tasks", name: "AgentsHub.Modules.Tasks 1.2.0", title: "AgentsHub.Modules.Tasks 1.2.0" }, "Hub", "Web"], onColClick: () => {} });
      expect(
        heads(container)
          .filter((h) => h.getAttribute("role") === "columnheader")
          .map((h) => h.getAttribute("aria-label")),
      ).toEqual(["AgentsHub.Modules.Tasks 1.2.0", null, null]);
    });
  });

  describe("arrow keys", () => {
    it("move the selected cell one step: onCellClick with the neighbour, and the focus follows", async () => {
      const onCellClick = vi.fn();
      const { container } = setup({ onCellClick, selected: { row: 1, col: 1 }, cell: () => ({ value: 1 }) });
      cellAt(container, 1, 1).focus();
      await userEvent.keyboard("{ArrowRight}");
      expect(onCellClick).toHaveBeenLastCalledWith(1, 2);
      expect(document.activeElement).toBe(cellAt(container, 1, 2));
      await userEvent.keyboard("{ArrowDown}");
      expect(onCellClick).toHaveBeenLastCalledWith(2, 2);
      await userEvent.keyboard("{ArrowLeft}{ArrowUp}");
      expect(onCellClick.mock.calls.map((c) => c.join(","))).toEqual(["1,2", "2,2", "2,1", "1,1"]);
    });

    it("stop at the edge and skip an inert cell", async () => {
      const onCellClick = vi.fn();
      const { container } = setup({ onCellClick, cell: (_r, _c, i, j) => ({ value: 1, inert: i === 0 && j === 1 }) });
      cellAt(container, 0, 0).focus();
      await userEvent.keyboard("{ArrowLeft}{ArrowUp}");
      expect(onCellClick).not.toHaveBeenCalled();
      await userEvent.keyboard("{ArrowRight}");
      expect(onCellClick).toHaveBeenLastCalledWith(0, 2);
    });

    it("the matrix is one tab stop: the selected cell, else the first cell", () => {
      const a = setup({ onCellClick: () => {}, selected: { row: 2, col: 1 }, cell: () => ({ value: 1 }) });
      expect([...a.container.querySelectorAll<HTMLElement>("[data-cell]")].filter((c) => c.tabIndex === 0).map((c) => c.dataset.cell)).toEqual(["2,1"]);
      a.unmount();
      const b = setup({ onCellClick: () => {}, cell: () => ({ value: 1 }) });
      expect([...b.container.querySelectorAll<HTMLElement>("[data-cell]")].filter((c) => c.tabIndex === 0).map((c) => c.dataset.cell)).toEqual(["0,0"]);
    });
  });

  describe("names", () => {
    it("a cell is named 'row, column: value'; an icon cell without a value says it is marked; an empty one says none", () => {
      const cell = (r: H, c: H): MatrixCellSpec | null => (r === "Core" && c === "Hub" ? { icon: "checkmark" } : r === "Hub" && c === "Hub" ? { value: 4 } : null);
      const { container } = setup({ cell });
      expect(cellAt(container, 0, 1).getAttribute("aria-label")).toBe("Core, Hub: marked");
      expect(cellAt(container, 1, 1).getAttribute("aria-label")).toBe("Hub, Hub: 4");
      expect(cellAt(container, 2, 0).getAttribute("aria-label")).toBe("Web, Core: none");
    });

    it("a tone is part of the name: an error or warning cell says so, with or without a value", () => {
      const cell = (r: H, c: H): MatrixCellSpec | null =>
        r === "Core" && c === "Hub" ? { icon: "exception", tone: "error" } : r === "Hub" && c === "Core" ? { icon: "warning", tone: "warning", value: "9.0 / 8.0" } : r === "Web" && c === "Web" ? { icon: "checkmark" } : null;
      const { container } = setup({ cell });
      expect(cellAt(container, 0, 1).getAttribute("aria-label")).toBe("Core, Hub: error");
      expect(cellAt(container, 1, 0).getAttribute("aria-label")).toBe("Hub, Core: 9.0 / 8.0, warning");
      expect(cellAt(container, 2, 2).getAttribute("aria-label")).toBe("Web, Web: marked");
    });

    it("a caller's label wins; a header named by an element is read from its title", () => {
      const { container } = render(<Matrix label="M" rows={[{ label: <b>x</b>, title: "Row X" }]} cols={["C"]} cell={() => ({ value: 1, label: "Row X uses C" })} />);
      expect(cellAt(container, 0, 0).getAttribute("aria-label")).toBe("Row X uses C");
      const d = render(<Matrix label="M" rows={[{ label: <b>x</b>, title: "Row X" }]} cols={["C"]} />);
      expect(d.container.querySelector("[data-cell]")!.getAttribute("aria-label")).toBe("Row X, C: none");
    });
  });

  describe("no cap", () => {
    const many = (n: number) => Array.from({ length: n }, (_, i) => `P${i}`);

    it("draws every row and every column it is given: the screen narrows, the kit does not cut", () => {
      const tall = render(<Matrix label="Tall" rows={many(205)} cols={many(2)} />);
      expect(tall.container.querySelectorAll(".ah-matrix__row")).toHaveLength(205);
      expect(tall.container.querySelectorAll("[data-cell]")).toHaveLength(410);
      tall.unmount();
      const wide = render(<Matrix label="Wide" rows={many(2)} cols={many(205)} />);
      expect(wide.container.querySelectorAll(".ah-matrix__col")).toHaveLength(205);
      expect(wide.container.querySelectorAll("[data-cell]")).toHaveLength(410);
      expect(wide.container.querySelector(".ah-matrix__cap")).toBeNull();
    });
  });
});

describe("MatrixCell", () => {
  it("draws heat, empty, planned and diff states as classes; an empty cell shows a dot, a value its text", () => {
    const { container } = render(
      <>
        <MatrixCell heat={3} value="12" />
        <MatrixCell empty />
        <MatrixCell state="planned" />
        <MatrixCell diff="added" />
        <MatrixCell dimmed />
      </>,
    );
    const cells = [...container.querySelectorAll<HTMLElement>(".ah-cell")];
    expect(cells.map((c) => c.className)).toEqual(["ah-cell ah-cell--heat-3", "ah-cell ah-cell--empty", "ah-cell ah-cell--planned", "ah-cell ah-cell--added", "ah-cell ah-cell--dimmed"]);
    expect(cells[0]!.textContent).toBe("12");
    expect(cells[1]!.textContent).toBe("·");
  });

  it("is a button only with onClick", async () => {
    const onClick = vi.fn();
    render(<MatrixCell onClick={onClick} label="Open" selected />);
    const b = screen.getByRole("button", { name: "Open" });
    expect(b.getAttribute("aria-pressed")).toBe("true");
    await userEvent.click(b);
    expect(onClick).toHaveBeenCalledTimes(1);
  });
});

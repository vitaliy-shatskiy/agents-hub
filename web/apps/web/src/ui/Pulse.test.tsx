// @vitest-environment jsdom
import { act, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { Board, BoardCard, type BoardCardData, type BoardColumn, type BoardProps } from "./Board";
import { Tree } from "./Tree";
import { DataTable, type Column, type DataTableProps } from "./DataTable";
import { ProjectBadge } from "./ProjectBadge";
import { TabBar } from "./TabBar";

interface Row {
  id: string;
  title: string;
}
const rows: Row[] = [1, 2, 3].map((n) => ({ id: `DEMO-${n}`, title: `Task ${n}` }));
const cols: Column<Row>[] = [
  { key: "id", label: "ID", kind: "id", width: 70 },
  { key: "title", label: "Title", grow: true },
];
const table = (over: Partial<DataTableProps<Row>> = {}) => <DataTable<Row> label="Tasks" columns={cols} rows={rows} rowKey={(r) => r.id} selectedId={null} onSelect={() => undefined} onOpen={() => undefined} active {...over} />;
const tr = (id: string) => screen.getByText(id).closest("tr") as HTMLElement;

const reduce = (on: boolean) => {
  window.matchMedia = vi.fn((q: string) => ({ matches: on && q.includes("reduce") }) as MediaQueryList);
};

beforeEach(() => reduce(false));
afterEach(() => {
  vi.useRealTimers();
  Reflect.deleteProperty(window, "matchMedia");
});

describe("DataTable pulse", () => {
  it("a pulse, a peak and a trace take ah-row--pulse, --peak and --trace; a row without one gets no class", () => {
    render(table({ pulse: { "DEMO-1": "pulse", "DEMO-2": "trace", "DEMO-3": "peak" } }));
    expect(tr("DEMO-1").className).toBe("ah-row--pulse");
    expect(tr("DEMO-2").className).toBe("ah-row--trace");
    expect(tr("DEMO-3").className).toBe("ah-row--peak");
  });

  it("without a pulse no row has a class", () => {
    render(table());
    expect(tr("DEMO-1").hasAttribute("class")).toBe(false);
  });

  it("a #n suffix names the same state and restarts a running pulse", () => {
    const { rerender } = render(table({ pulse: { "DEMO-1": "pulse#1" } }));
    const el = tr("DEMO-1");
    expect(el.className).toBe("ah-row--pulse");
    const remove = vi.spyOn(el.classList, "remove");
    rerender(table({ pulse: { "DEMO-1": "pulse#2" } }));
    expect(remove).toHaveBeenCalledWith("ah-row--pulse");
    expect(el.className).toBe("ah-row--pulse");
  });

  it("reduced motion draws the stripe only: a pulse becomes a trace and never restarts", () => {
    reduce(true);
    const { rerender } = render(table({ pulse: { "DEMO-1": "pulse#1" } }));
    expect(tr("DEMO-1").className).toBe("ah-row--trace");
    const remove = vi.spyOn(tr("DEMO-1").classList, "remove");
    rerender(table({ pulse: { "DEMO-1": "pulse#2" } }));
    expect(remove).not.toHaveBeenCalled();
  });

  it("the stripe goes after 60 s; a new value starts the 60 s again", () => {
    vi.useFakeTimers();
    const { rerender } = render(table({ pulse: { "DEMO-1": "trace", "DEMO-2": "pulse" } }));
    act(() => void vi.advanceTimersByTime(59_000));
    expect(tr("DEMO-1").className).toBe("ah-row--trace");
    rerender(table({ pulse: { "DEMO-1": "trace", "DEMO-2": "pulse#2" } }));
    act(() => void vi.advanceTimersByTime(1_000));
    expect(tr("DEMO-1").hasAttribute("class")).toBe(false);
    expect(tr("DEMO-2").className).toBe("ah-row--pulse");
    act(() => void vi.advanceTimersByTime(59_000));
    expect(tr("DEMO-2").hasAttribute("class")).toBe(false);
  });

  it("the stripe ends when the row BECOMES selected", () => {
    const { rerender } = render(table({ pulse: { "DEMO-1": "pulse", "DEMO-2": "trace" } }));
    expect(tr("DEMO-1").className).toBe("ah-row--pulse");
    rerender(table({ selectedId: "DEMO-1", pulse: { "DEMO-1": "pulse", "DEMO-2": "trace" } }));
    expect(tr("DEMO-1").hasAttribute("class")).toBe(false);
    expect(tr("DEMO-2").className).toBe("ah-row--trace");
  });

  it("a row already selected when its change arrives keeps its look and the stripe", () => {
    const { rerender } = render(table({ selectedId: "DEMO-1" }));
    rerender(table({ selectedId: "DEMO-1", pulse: { "DEMO-1": "pulse" } }));
    expect(tr("DEMO-1").className).toBe("ah-row--pulse");
    expect(tr("DEMO-1").getAttribute("aria-selected")).toBe("true");
  });

  it("a row selected from the first render keeps the stripe too", () => {
    render(table({ selectedId: "DEMO-1", pulse: { "DEMO-1": "trace" } }));
    expect(tr("DEMO-1").className).toBe("ah-row--trace");
  });

  it("a row dropped from pulse and sent again with the same plain value pulses again, also after its 60 s", () => {
    vi.useFakeTimers();
    const { rerender } = render(table({ pulse: { "DEMO-1": "pulse" } }));
    act(() => void vi.advanceTimersByTime(60_000));
    expect(tr("DEMO-1").hasAttribute("class")).toBe(false);
    rerender(table({ pulse: {} }));
    rerender(table({ pulse: { "DEMO-1": "pulse" } }));
    expect(tr("DEMO-1").className).toBe("ah-row--pulse");
    act(() => void vi.advanceTimersByTime(60_000));
    expect(tr("DEMO-1").hasAttribute("class")).toBe(false);
  });

  it("no timer outlives the table or the id", () => {
    vi.useFakeTimers();
    const { rerender, unmount } = render(table({ pulse: { "DEMO-1": "trace", "DEMO-2": "pulse" } }));
    expect(vi.getTimerCount()).toBe(2);
    rerender(table({ pulse: { "DEMO-2": "pulse" } }));
    expect(vi.getTimerCount()).toBe(1);
    unmount();
    expect(vi.getTimerCount()).toBe(0);
  });

  it("said once in a polite live region, not kept on the row", () => {
    vi.useFakeTimers();
    const { rerender } = render(table());
    const region = screen.getByRole("status");
    expect(region.getAttribute("aria-live")).toBe("polite");
    expect(region.textContent).toBe("");
    rerender(table({ pulse: { "DEMO-1": "pulse", "DEMO-2": "trace" } }));
    expect(region.textContent).toBe("2 changed just now");
    expect(tr("DEMO-1").hasAttribute("aria-description")).toBe(false);
    act(() => void vi.advanceTimersByTime(2_000));
    expect(region.textContent).toBe("");
  });

  it("keeps the classes of rowClass beside the pulse", () => {
    render(table({ rowClass: () => "mine", pulse: { "DEMO-1": "trace" } }));
    expect(tr("DEMO-1").className).toBe("mine ah-row--trace");
  });
});

describe("DataTable outOfFilter, outNote, hoverId", () => {
  it("a kept row takes ah-row--out and its note as tooltip and description; the others do not", () => {
    render(table({ outOfFilter: ["DEMO-2"], outNote: "1 changed, no longer ready" }));
    expect(tr("DEMO-2").className).toBe("ah-row--out");
    expect(tr("DEMO-2").getAttribute("title")).toBe("1 changed, no longer ready");
    expect(tr("DEMO-2").getAttribute("aria-description")).toBe("1 changed, no longer ready");
    expect(tr("DEMO-1").hasAttribute("title")).toBe(false);
    expect(tr("DEMO-3").hasAttribute("class")).toBe(false);
  });

  it("outNote may be a function of the row", () => {
    render(table({ outOfFilter: ["DEMO-3"], outNote: (r) => `${r.id} is no longer ready` }));
    expect(tr("DEMO-3").getAttribute("title")).toBe("DEMO-3 is no longer ready");
  });

  it("hoverId draws the hover fill on one row", () => {
    render(table({ hoverId: "DEMO-2" }));
    expect(tr("DEMO-2").className).toBe("ah-row--hover");
    expect(tr("DEMO-1").hasAttribute("class")).toBe(false);
  });

  it("a row can be pulsing, kept and hovered at once", () => {
    render(table({ pulse: { "DEMO-1": "trace" }, outOfFilter: ["DEMO-1"], hoverId: "DEMO-1" }));
    expect(tr("DEMO-1").className).toBe("ah-row--trace ah-row--out ah-row--hover");
  });
});

const data = (over: Partial<BoardCardData> = {}): BoardCardData => ({
  id: "DEMO-139",
  code: "DEMO-139",
  color: 2,
  work: false,
  title: "Fix the loader",
  priority: "P2",
  waiting: false,
  blockedBy: null,
  ...over,
});
const bcard = (over: Partial<BoardCardData> = {}) => <BoardCard {...data(over)} selected={false} active />;

describe("BoardCard pulse and moved (README BoardCard)", () => {
  it("pulse, peak and trace take ah-bcard--pulse, --peak and --trace and are announced", () => {
    for (const state of ["pulse", "peak", "trace"] as const) {
      const { container, unmount } = render(bcard({ pulse: state }));
      const el = container.querySelector("article")!;
      expect(el.classList.contains(`ah-bcard--${state}`)).toBe(true);
      expect(el.getAttribute("aria-label")).toBe("DEMO-139, Fix the loader");
      expect(el.querySelector("[role=status]")!.textContent).toBe("");
      unmount();
    }
  });

  it("a change that arrives is said once in the live region", () => {
    const { container, rerender } = render(bcard());
    rerender(bcard({ pulse: "pulse" }));
    expect(container.querySelector("[role=status]")!.textContent).toBe("DEMO-139: changed just now");
  });

  it("the stripe ends when the card becomes selected, and stays on a card selected when the change arrived", () => {
    const { container, rerender } = render(bcard({ pulse: "trace" }));
    const cls = () => container.querySelector("article")!.className;
    expect(cls()).toContain("ah-bcard--trace");
    rerender(<BoardCard {...data({ pulse: "trace" })} selected active />);
    expect(cls()).not.toContain("ah-bcard--trace");
    const other = render(<BoardCard {...data()} selected active />);
    other.rerender(<BoardCard {...data({ pulse: "trace" })} selected active />);
    expect(other.container.querySelector("article")!.className).toContain("ah-bcard--trace");
  });

  it("reduced motion: a pulse is the stripe only", () => {
    reduce(true);
    const { container } = render(bcard({ pulse: "pulse" }));
    const cls = container.querySelector("article")!.className;
    expect(cls).toContain("ah-bcard--trace");
    expect(cls).not.toContain("ah-bcard--pulse");
  });

  it("the stripe goes after 60 s", () => {
    vi.useFakeTimers();
    const { container } = render(bcard({ pulse: "trace" }));
    expect(container.querySelector("article")!.className).toContain("ah-bcard--trace");
    act(() => void vi.advanceTimersByTime(60_000));
    expect(container.querySelector("article")!.className).not.toContain("ah-bcard--trace");
  });

  it("moved draws the dashed placeholder: ah-bcard--moved, the id, an arrow and the column; no click, no tab stop", () => {
    const onSelect = vi.fn();
    const { container } = render(<BoardCard {...data({ moved: "In progress" })} selected={false} active tabIndex={0} onSelect={onSelect} />);
    const el = container.querySelector("article")!;
    expect(el.classList.contains("ah-bcard--moved")).toBe(true);
    const note = el.querySelector(".ah-bcard__moved")!;
    expect(note.querySelector(".ah-mono")!.textContent).toBe("DEMO-139");
    expect(note.querySelector(".ah-bcard__moved-to")!.textContent).toBe("In progress");
    expect(note.querySelector("svg")).not.toBeNull();
    expect(el.getAttribute("aria-label")).toBe("DEMO-139, Fix the loader, moved to In progress");
    const button = el.querySelector("button")!;
    expect(button.tabIndex).toBe(-1);
    button.click();
    expect(onSelect).not.toHaveBeenCalled();
  });

  it("an ordinary card has no placeholder", () => {
    const { container } = render(bcard());
    expect(container.querySelector(".ah-bcard__moved")).toBeNull();
    expect(container.querySelector("article")!.className).toBe("ah-bcard");
  });

  it("unconfirmed draws the hollow square on the card", () => {
    const { container } = render(bcard({ unconfirmed: true }));
    expect(container.querySelector(".ah-swatch")!.className).toBe("ah-swatch ah-swatch--none");
  });
});

describe("ProjectBadge and TabBar unconfirmed (README ProjectBadge, TabBar)", () => {
  it("a hollow square, the word beside the name, no colour slot", () => {
    const { container } = render(<ProjectBadge color={3} code="SB" name="sample-bench" unconfirmed />);
    expect(container.querySelector(".ah-project")!.className).toBe("ah-project ah-project--unconfirmed");
    expect(container.querySelector(".ah-swatch")!.className).toBe("ah-swatch ah-swatch--none");
    expect(container.querySelector(".ah-project__name")!.textContent).toBe("sample-bench");
    expect(container.querySelector(".ah-project__state")!.textContent).toBe("unconfirmed");
    expect(container.querySelector(".ah-project__state")!.className).toContain("ah-chip");
  });

  it("the short form says it to screen readers only; the tooltip says who created it", () => {
    const { container } = render(<ProjectBadge color={null} code="SB" name="sample-bench" short unconfirmed by="agent s-12, 09.10 14:02" />);
    expect(container.querySelector(".ah-project__state")).toBeNull();
    expect(container.querySelector(".ah-visually-hidden")!.textContent).toBe(", unconfirmed");
    expect(container.querySelector(".ah-project")!.getAttribute("title")).toContain("agent s-12, 09.10 14:02");
  });

  it("a confirmed project is unchanged", () => {
    const { container } = render(<ProjectBadge color={3} code="DEMO" name="Agents Hub" />);
    expect(container.querySelector(".ah-project")!.className).toBe("ah-project");
    expect(container.querySelector(".ah-swatch")!.className).toBe("ah-swatch ah-project-3");
    expect(container.querySelector(".ah-project__state")).toBeNull();
  });

  it("a tab of an unconfirmed project draws the hollow square instead of the swatch", () => {
    const tabs = [
      { id: "a", label: "Loader", code: "SB-1", color: 3, unconfirmed: true },
      { id: "b", label: "Other", code: "DEMO-1", color: 3 },
    ];
    const { container } = render(<TabBar tabs={tabs} active="a" onSelect={() => undefined} />);
    const swatches = [...container.querySelectorAll(".ah-swatch")].map((x) => x.className);
    expect(swatches).toEqual(["ah-swatch ah-swatch--none", "ah-swatch ah-project-3"]);
    const name = screen.getByRole("tab", { name: /Loader/ }).textContent ?? "";
    expect(name.match(/unconfirmed/g)).toHaveLength(1);
    expect(container.querySelector(".ah-swatch--none")!.getAttribute("aria-hidden")).toBe("true");
  });
});

const bcol = (id: BoardColumn["id"], cards: BoardCardData[]): BoardColumn => ({ id, cards, total: cards.length, collapsed: false });
function board(columns: BoardColumn[], selectedId: string | null = null) {
  const onSelect = vi.fn();
  const view = render(<Board label="Board" columns={columns} selectedId={selectedId} active onSelect={onSelect} onOpen={vi.fn()} canDrop={() => true} onMove={vi.fn()} onCollapse={vi.fn()} onMore={vi.fn()} />);
  return { onSelect, ...view };
}
const title = (id: string) => screen.getByRole("button", { name: `Task ${id}` });
const cd = (id: string, over: Partial<BoardCardData> = {}) => data({ id, code: id, title: `Task ${id}`, ...over });

describe("Board keyboard over moved placeholders", () => {
  it("ArrowDown and ArrowUp pass over a moved card", () => {
    const { onSelect } = board([bcol("open", [cd("DEMO-1"), cd("DEMO-2", { moved: "In progress" }), cd("DEMO-3")])], "DEMO-1");
    fireEvent.keyDown(title("DEMO-1"), { key: "ArrowDown" });
    expect(onSelect).toHaveBeenLastCalledWith("DEMO-3");
    fireEvent.keyDown(title("DEMO-3"), { key: "ArrowUp" });
    expect(onSelect).toHaveBeenLastCalledWith("DEMO-1");
  });

  it("ArrowDown at the last real card goes nowhere when only a placeholder is below", () => {
    const { onSelect } = board([bcol("open", [cd("DEMO-1"), cd("DEMO-2", { moved: "Done" })])], "DEMO-1");
    fireEvent.keyDown(title("DEMO-1"), { key: "ArrowDown" });
    expect(onSelect).not.toHaveBeenCalled();
  });

  it("ArrowRight lands on a real card of the next column, never a placeholder", () => {
    const { onSelect } = board([bcol("open", [cd("DEMO-1")]), bcol("in_progress", [cd("DEMO-2", { moved: "Done" }), cd("DEMO-3")])], "DEMO-1");
    fireEvent.keyDown(title("DEMO-1"), { key: "ArrowRight" });
    expect(onSelect).toHaveBeenLastCalledWith("DEMO-3");
  });

  it("the tab stop is the first real card when the first card is a placeholder", () => {
    board([bcol("open", [cd("DEMO-1", { moved: "Done" }), cd("DEMO-2"), cd("DEMO-3")])]);
    expect([title("DEMO-1"), title("DEMO-2"), title("DEMO-3")].map((b) => b.tabIndex)).toEqual([-1, 0, -1]);
  });

  it("a selected placeholder is not the tab stop either", () => {
    board([bcol("open", [cd("DEMO-1"), cd("DEMO-2", { moved: "Done" })])], "DEMO-2");
    expect([title("DEMO-1"), title("DEMO-2")].map((b) => b.tabIndex)).toEqual([0, -1]);
  });

  it("a placeholder is not draggable", () => {
    const { container } = board([bcol("open", [cd("DEMO-1", { moved: "Done" })]), bcol("done", [])]);
    fireEvent.pointerDown(title("DEMO-1"), { button: 0, clientX: 1, clientY: 1, pointerId: 1 });
    fireEvent.pointerMove(window, { clientX: 100, clientY: 1, pointerId: 1 });
    expect(container.querySelector(".ah-bghost")).toBeNull();
  });
});

// The moved placeholder carries the same id as the real card: every lookup by id must tell the two apart.
describe("Board: the moved placeholder shares the id of the real card in another column", () => {
  const X = "DEMO-139";
  const before = (): BoardColumn[] => [bcol("open", [cd("DEMO-1"), cd(X), cd("DEMO-3")]), bcol("in_progress", [cd("DEMO-4"), cd("DEMO-5")]), bcol("blocked", [])];
  const after = (over: Partial<BoardCardData> = {}, ph: Partial<BoardCardData> = {}): BoardColumn[] => [
    bcol("open", [cd("DEMO-1"), cd(X, { moved: "In progress", ...ph }), cd("DEMO-3")]),
    bcol("in_progress", [cd("DEMO-4"), cd(X, over), cd("DEMO-5")]),
    bcol("blocked", []),
    { ...bcol("done", []), collapsed: true },
  ];
  /** By column, so the lookup leans on no attribute under test. */
  const cardIn = (col: string, id: string) => document.querySelector<HTMLElement>(`[data-column="${col}"] [data-card="${id}"]`)!;
  const btnIn = (col: string, id: string) => cardIn(col, id).querySelector<HTMLButtonElement>(".ah-bcard__title")!;

  function mount(columns: BoardColumn[], selectedId: string | null = null, over: Partial<BoardProps> = {}) {
    const props = { onSelect: vi.fn(), onOpen: vi.fn(), canDrop: vi.fn((): true | string => true), onMove: vi.fn() };
    const rest = { label: "Board", active: true, onCollapse: vi.fn(), onMore: vi.fn(), ...props, ...over };
    const view = render(<Board {...rest} columns={columns} selectedId={selectedId} />);
    const show = (next: BoardColumn[], sel: string | null = selectedId) => view.rerender(<Board {...rest} columns={next} selectedId={sel} />);
    return { props, show, ...view };
  }

  it("the selected task's real card is the tab stop, not the first card and not the placeholder", () => {
    const { container } = mount(after(), X);
    const stops = [...container.querySelectorAll<HTMLElement>(".ah-bcard__title")].filter((b) => b.tabIndex === 0);
    expect(stops).toEqual([btnIn("in_progress", X)]);
    expect(btnIn("open", X).tabIndex).toBe(-1);
  });

  it("only the real card is selected: aria-current, the selected class, and nothing on the placeholder", () => {
    mount(after(), X);
    expect(cardIn("in_progress", X).getAttribute("aria-current")).toBe("true");
    expect(cardIn("in_progress", X).className).toContain("ah-bcard--selected");
    expect(cardIn("open", X).hasAttribute("aria-current")).toBe(false);
    expect(cardIn("open", X).className).not.toContain("ah-bcard--selected");
  });

  it("the placeholder is marked data-moved and the real card is not", () => {
    mount(after());
    expect(cardIn("open", X).hasAttribute("data-moved")).toBe(true);
    expect(cardIn("in_progress", X).hasAttribute("data-moved")).toBe(false);
    expect(document.querySelectorAll(`[data-card="${X}"]:not([data-moved])`)).toHaveLength(1);
  });

  it("Ctrl+Shift+Right: once the card has moved, the focus is on the real card in its new column", () => {
    const { props, show } = mount(before(), X);
    fireEvent.keyDown(btnIn("open", X), { key: "ArrowRight", ctrlKey: true, shiftKey: true });
    expect(props.onMove).toHaveBeenCalledWith(expect.objectContaining({ id: X }), "in_progress", "open");
    show(after(), X);
    expect(document.activeElement).toBe(btnIn("in_progress", X));
  });

  it("an arrow onto the moved task focuses its real card, not the placeholder before it", () => {
    const cols = [bcol("open", [cd("DEMO-1"), cd(X, { moved: "In progress" })]), bcol("in_progress", [cd(X), cd("DEMO-4")])];
    const { props, show } = mount(cols, "DEMO-1");
    fireEvent.keyDown(btnIn("open", "DEMO-1"), { key: "ArrowRight" });
    expect(props.onSelect).toHaveBeenLastCalledWith(X);
    show(cols, X);
    expect(document.activeElement).toBe(btnIn("in_progress", X));
  });

  it("ArrowRight from a card below a placeholder keeps the row among the real cards", () => {
    const cols = [bcol("open", [cd(X, { moved: "In progress" }), cd("DEMO-1")]), bcol("in_progress", [cd("DEMO-4"), cd(X), cd("DEMO-5")])];
    const { props } = mount(cols, "DEMO-1");
    fireEvent.keyDown(btnIn("open", "DEMO-1"), { key: "ArrowRight" });
    expect(props.onSelect).toHaveBeenLastCalledWith("DEMO-4");
  });

  it("ArrowDown and ArrowUp pass over the placeholder of a task that lives in another column", () => {
    const { props } = mount(after(), "DEMO-1");
    fireEvent.keyDown(btnIn("open", "DEMO-1"), { key: "ArrowDown" });
    expect(props.onSelect).toHaveBeenLastCalledWith("DEMO-3");
    fireEvent.keyDown(btnIn("open", "DEMO-3"), { key: "ArrowUp" });
    expect(props.onSelect).toHaveBeenLastCalledWith("DEMO-1");
  });

  it("the placeholder's button does nothing on a key (Enter, arrows, Ctrl+Shift+arrows)", () => {
    const { props } = mount(after(), X);
    for (const init of [{ key: "Enter" }, { key: "ArrowDown" }, { key: "ArrowRight" }, { key: "ArrowRight", ctrlKey: true, shiftKey: true }]) fireEvent.keyDown(btnIn("open", X), init);
    expect(props.onOpen).not.toHaveBeenCalled();
    expect(props.onSelect).not.toHaveBeenCalled();
    expect(props.onMove).not.toHaveBeenCalled();
  });

  it("no duplicate React key: the task's placeholder and its real card in one column (it came back before the refresh)", () => {
    const spy = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      mount([bcol("open", [cd(X, { moved: "In progress" }), cd(X)]), bcol("in_progress", [cd(X, { moved: "Open" })])]);
      expect(spy.mock.calls.filter((c) => String(c[0]).includes("same key"))).toEqual([]);
    } finally {
      spy.mockRestore();
    }
  });

  it("the drag takes the real card: its column, its copy, its dimming; the placeholder is not dimmed", () => {
    const { props, container } = mount(after());
    fireEvent.pointerDown(btnIn("in_progress", X), { button: 0, clientX: 10, clientY: 10, pointerId: 1 });
    fireEvent.pointerMove(container.querySelector('[data-column="done"]')!, { clientX: 90, clientY: 10, pointerId: 1 });
    expect(container.querySelectorAll(".ah-bcard--dragging")).toHaveLength(1);
    expect(cardIn("in_progress", X).className).toContain("ah-bcard--dragging");
    expect(cardIn("open", X).className).not.toContain("ah-bcard--dragging");
    expect(container.querySelector(".ah-bghost .ah-bcard--moved")).toBeNull();
    fireEvent.pointerUp(container.querySelector('[data-column="done"]')!, { clientX: 90, clientY: 10, pointerId: 1 });
    expect(props.canDrop).toHaveBeenLastCalledWith(expect.objectContaining({ id: X }), "done", "in_progress");
    const [card, to, from] = props.onMove.mock.calls[0]! as [BoardCardData, string, string];
    expect(card.moved).toBeUndefined();
    expect([to, from]).toEqual(["done", "in_progress"]);
  });

  it("a refused keyboard move prints its reason under the real card only", () => {
    const reason = "Blocked comes from links: add a blocks link instead";
    const { container } = mount(after(), X, { canDrop: () => reason });
    fireEvent.keyDown(btnIn("in_progress", X), { key: "ArrowRight", ctrlKey: true, shiftKey: true });
    expect(container.querySelectorAll(".ah-bnote--no")).toHaveLength(1);
    expect(cardIn("in_progress", X).nextElementSibling!.textContent).toBe(reason);
  });

  it("an all-placeholder board (the rest collapsed) still has a tab stop: the board itself", () => {
    const cols = [bcol("open", [cd(X, { moved: "Done" })]), { ...bcol("done", [cd(X)]), collapsed: true }];
    const { container } = mount(cols);
    expect(container.querySelector<HTMLElement>('[role="group"]')!.tabIndex).toBe(0);
    expect([...container.querySelectorAll<HTMLElement>(".ah-bcard__title")].filter((b) => b.tabIndex === 0)).toEqual([]);
  });

  it("a board with a real card visible keeps its single tab stop on that card, not on the board", () => {
    const { container } = mount(after());
    expect(container.querySelector<HTMLElement>('[role="group"]')!.tabIndex).toBe(-1);
    expect([...container.querySelectorAll<HTMLElement>(".ah-bcard__title")].filter((b) => b.tabIndex === 0)).toHaveLength(1);
  });

  describe("a Ctrl+Shift+Arrow move whose onMove lands later (a dialog, a mutation)", () => {
    const slow = () => {
      const view = mount(before(), X);
      const old = btnIn("open", X);
      old.focus();
      fireEvent.keyDown(old, { key: "ArrowRight", ctrlKey: true, shiftKey: true });
      expect(view.props.onMove).toHaveBeenCalledTimes(1);
      return view;
    };

    it("keeps the focus request over unrelated renders and lands the focus on the moved real card", () => {
      const { show } = slow();
      show(before(), X);
      const other = before();
      other[1]!.cards[0] = cd("DEMO-4", { pulse: "trace" });
      show(other, X);
      expect(document.activeElement).toBe(btnIn("open", X));
      show(after(), X);
      expect(document.activeElement).toBe(btnIn("in_progress", X));
    });

    it("is forgotten after 5 s", () => {
      vi.useFakeTimers();
      const { show } = slow();
      act(() => void vi.advanceTimersByTime(5_100));
      show(after(), X);
      expect(document.activeElement).not.toBe(btnIn("in_progress", X));
    });

    it("still lands just inside the 5 s", () => {
      vi.useFakeTimers();
      const { show } = slow();
      act(() => void vi.advanceTimersByTime(4_900));
      show(after(), X);
      expect(document.activeElement).toBe(btnIn("in_progress", X));
    });

    it("is forgotten at the next user action (a pointer press elsewhere)", () => {
      const { show } = slow();
      fireEvent.pointerDown(document.body, { button: 0, pointerId: 1 });
      show(after(), X);
      expect(document.activeElement).not.toBe(btnIn("in_progress", X));
    });

    it("leaves no timer or listener behind when the board goes", () => {
      vi.useFakeTimers();
      const { unmount } = slow();
      const pending = vi.getTimerCount();
      unmount();
      expect(vi.getTimerCount()).toBe(pending - 1);
    });
  });

  it("Show more counts the real cards: a placeholder is not a loaded task", () => {
    const { container } = mount([{ ...bcol("open", [cd("DEMO-1"), cd(X, { moved: "In progress" })]), total: 2 }, bcol("in_progress", [cd(X)])]);
    expect(container.querySelector(".ah-bcol__body > button")!.textContent).toBe("Show more (1 left)");
  });

  it("one live region for the board: N changed cards, one announcement; the placeholder's pulse adds none", () => {
    const { container, show } = mount(after());
    expect(container.querySelectorAll('[role="status"]')).toHaveLength(1);
    const region = container.querySelector('[role="status"]')!;
    expect(region.getAttribute("aria-live")).toBe("polite");
    expect(region.textContent).toBe("");
    const cols = after({ pulse: "pulse" }, { pulse: "pulse" });
    cols[0]!.cards[0] = cd("DEMO-1", { pulse: "trace" });
    show(cols);
    expect(container.querySelectorAll('[role="status"]')).toHaveLength(1);
    expect(region.textContent).toBe("2 changed just now");
  });

  it("a card that changed column and pulses there is announced once, and the placeholder does not pulse", () => {
    const { container, show } = mount(before());
    show(after({ pulse: "pulse" }, { pulse: "pulse" }));
    expect(container.querySelector('[role="status"]')!.textContent).toBe("1 changed just now");
    expect(cardIn("in_progress", X).className).toContain("ah-bcard--pulse");
    expect(cardIn("open", X).className).not.toContain("ah-bcard--pulse");
  });
});

describe("BoardCard placeholder (moved) is inert", () => {
  it("never selected, dragged, pulsing or announcing, whatever its props say", () => {
    const { container, rerender } = render(<BoardCard {...data({ moved: "Done" })} selected active dragging pulse="trace" />);
    const el = container.querySelector("article")!;
    for (const cls of ["ah-bcard--selected", "ah-bcard--active", "ah-bcard--dragging", "ah-bcard--trace"]) expect(el.classList.contains(cls)).toBe(false);
    expect(el.hasAttribute("aria-current")).toBe(false);
    expect(el.hasAttribute("data-moved")).toBe(true);
    rerender(<BoardCard {...data({ moved: "Done", pulse: "pulse" })} selected active />);
    expect(container.querySelector("[role=status]")).toBeNull();
  });

  it("announce={false} draws no live region of its own", () => {
    const { container } = render(<BoardCard {...data()} selected={false} active announce={false} />);
    expect(container.querySelector("[role=status]")).toBeNull();
  });
});

describe("Tree unconfirmed", () => {
  it("a project node draws the hollow square and the word beside the name", () => {
    const { container } = render(
      <Tree
        label="Projects"
        nodes={[
          { id: "ib", label: "sample-bench", color: null, unconfirmed: true },
          { id: "dm", label: "Demo Project", color: 2 },
        ]}
        selectedId={null}
        onSelect={() => undefined}
        expanded={new Set()}
        onExpand={() => undefined}
      />,
    );
    const rows = container.querySelectorAll("li");
    expect(rows[0]!.querySelector(".ah-swatch")!.className).toBe("ah-swatch ah-swatch--none");
    expect(rows[0]!.querySelector(".ah-project__state")!.textContent).toBe("unconfirmed");
    expect(rows[0]!.querySelector(".ah-project__name")!.textContent).toBe("sample-bench");
    expect(rows[1]!.querySelector(".ah-project__state")).toBeNull();
  });
});

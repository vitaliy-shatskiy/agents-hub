// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { DisplayStatus } from "@agentshub/core/tasks/vocab";
import { Board, type BoardCardData, type BoardColumn, type BoardProps } from "./Board";

const card = (id: string, over: Partial<BoardCardData> = {}): BoardCardData => ({
  id,
  code: id,
  color: 1,
  work: false,
  title: `Task ${id}`,
  priority: "P2",
  waiting: false,
  blockedBy: null,
  ...over,
});
const column = (id: DisplayStatus, cards: BoardCardData[], over: Partial<BoardColumn> = {}): BoardColumn => ({ id, cards, total: cards.length, collapsed: false, ...over });

const columns = (): BoardColumn[] => [
  column("open", [card("DEMO-1"), card("DEMO-2")]),
  column("in_progress", [card("DEMO-3", { blockedBy: "DEMO-9, DEMO-10" })]),
  column("blocked", []),
  column("done", [], { collapsed: true }),
  column("dropped", [], { collapsed: true }),
];

function setup(over: Partial<BoardProps> = {}) {
  const props: BoardProps = {
    label: "Board",
    columns: columns(),
    selectedId: null,
    active: true,
    onSelect: vi.fn(),
    onOpen: vi.fn(),
    canDrop: vi.fn(() => true as const),
    onMove: vi.fn(),
    onCollapse: vi.fn(),
    onMore: vi.fn(),
    ...over,
  };
  const view = render(<Board {...props} />);
  return { props, ...view };
}

const titleOf = (id: string) => screen.getByRole("button", { name: `Task ${id}` });
const colEl = (c: HTMLElement, id: string) => c.querySelector<HTMLElement>(`[data-column="${id}"]`)!;
const press = (id: string, x = 10, y = 10) => fireEvent.pointerDown(titleOf(id), { button: 0, clientX: x, clientY: y, pointerId: 1 });
const at = (x: number) => ({ clientX: x, clientY: 10, pointerId: 1 });

describe("Board drag", () => {
  it("a 3 px move then release is a click: it selects and calls no move", () => {
    const { props, container } = setup();
    press("DEMO-1");
    fireEvent.pointerMove(colEl(container, "in_progress"), at(13));
    expect(container.querySelector(".ah-bghost")).toBeNull();
    fireEvent.pointerUp(colEl(container, "in_progress"), at(13));
    fireEvent.click(titleOf("DEMO-1"));
    expect(props.onSelect).toHaveBeenCalledWith("DEMO-1");
    expect(props.onMove).not.toHaveBeenCalled();
  });

  it("a drag starts after 4 px, shows where the card goes and leaves the selection alone", () => {
    const { props, container } = setup();
    press("DEMO-1");
    fireEvent.pointerMove(colEl(container, "in_progress"), at(40));
    expect(container.querySelector(".ah-bghost")).not.toBeNull();
    expect(container.querySelector(".ah-bcard--dragging")).not.toBeNull();
    expect(colEl(container, "in_progress").className).toContain("ah-bcol--drop-ok");
    expect(container.querySelector(".ah-bnote--ok")!.textContent).toBe("Move to in progress");
    fireEvent.pointerUp(colEl(container, "in_progress"), at(40));
    fireEvent.click(titleOf("DEMO-1"));
    expect(props.onMove).toHaveBeenCalledWith(expect.objectContaining({ id: "DEMO-1" }), "in_progress", "open");
    expect(props.onSelect).not.toHaveBeenCalled();
    expect(container.querySelector(".ah-bghost")).toBeNull();
  });

  it("a refused drop prints the sentence in .ah-bnote--no and calls no onMove", () => {
    const reason = "Blocked comes from links: add a blocks link instead";
    const canDrop = vi.fn((_c: BoardCardData, to: DisplayStatus) => (to === "blocked" ? reason : (true as const)));
    const { props, container } = setup({ canDrop });
    press("DEMO-1");
    fireEvent.pointerMove(colEl(container, "blocked"), at(60));
    expect(container.querySelector(".ah-bnote--no")!.textContent).toBe(reason);
    expect(colEl(container, "blocked").className).toContain("ah-bcol--drop-no");
    expect(canDrop).toHaveBeenCalledWith(expect.objectContaining({ id: "DEMO-1" }), "blocked", "open");
    fireEvent.pointerUp(colEl(container, "blocked"), at(60));
    expect(props.onMove).not.toHaveBeenCalled();
  });

  it("Esc cancels the drag", () => {
    const { props, container } = setup();
    press("DEMO-1");
    fireEvent.pointerMove(colEl(container, "in_progress"), at(40));
    expect(container.querySelector(".ah-bghost")).not.toBeNull();
    fireEvent.keyDown(window, { key: "Escape" });
    expect(container.querySelector(".ah-bghost")).toBeNull();
    fireEvent.pointerUp(colEl(container, "in_progress"), at(40));
    expect(props.onMove).not.toHaveBeenCalled();
  });

  it("collapsed done and dropped still take drops", () => {
    const { props, container } = setup();
    press("DEMO-3");
    fireEvent.pointerMove(colEl(container, "done"), at(80));
    expect(colEl(container, "done").className).toContain("ah-bcol--drop-ok");
    fireEvent.pointerUp(colEl(container, "done"), at(80));
    expect(props.onMove).toHaveBeenCalledWith(expect.objectContaining({ id: "DEMO-3" }), "done", "in_progress");
  });

  it("dropping on its own column moves nothing", () => {
    const { props, container } = setup();
    press("DEMO-1");
    fireEvent.pointerMove(colEl(container, "open"), at(40));
    fireEvent.pointerUp(colEl(container, "open"), at(40));
    expect(props.onMove).not.toHaveBeenCalled();
  });
});

describe("Board keyboard and states", () => {
  it("Ctrl+Shift+Right moves the card to the next status", () => {
    const { props } = setup();
    fireEvent.keyDown(titleOf("DEMO-1"), { key: "ArrowRight", ctrlKey: true, shiftKey: true });
    expect(props.onMove).toHaveBeenCalledWith(expect.objectContaining({ id: "DEMO-1" }), "in_progress", "open");
  });

  it("a refused keyboard move prints the reason under the card until the next key", () => {
    const reason = "Blocked comes from links: add a blocks link instead";
    const { props, container } = setup({ canDrop: (_c, to) => (to === "blocked" ? reason : true) });
    fireEvent.keyDown(titleOf("DEMO-3"), { key: "ArrowRight", ctrlKey: true, shiftKey: true });
    expect(props.onMove).not.toHaveBeenCalled();
    expect(container.querySelector('[data-card="DEMO-3"] + .ah-bnote--no')!.textContent).toBe(reason);
    fireEvent.keyDown(titleOf("DEMO-3"), { key: "ArrowUp" });
    expect(container.querySelector(".ah-bnote--no")).toBeNull();
  });

  it("noteFor draws the screen's note right under that card, never under a moved placeholder, and nothing for a card without one", () => {
    const note = (id: string) => (id === "DEMO-1" ? <p className="note-probe">Changed meanwhile - drag again</p> : null);
    const { container } = setup({
      noteFor: note,
      columns: [column("open", [card("DEMO-1", { moved: "In progress" }), card("DEMO-1"), card("DEMO-2")]), column("in_progress", [card("DEMO-3")])],
    });
    const notes = container.querySelectorAll(".note-probe");
    expect(notes).toHaveLength(1);
    // Under the real card, not under the dashed placeholder before it.
    expect(container.querySelector('[data-card="DEMO-1"]:not([data-moved]) + .note-probe')!.textContent).toBe("Changed meanwhile - drag again");
    expect(container.querySelector('[data-card="DEMO-1"][data-moved] + .note-probe')).toBeNull();
    expect(container.querySelector('[data-card="DEMO-2"] + .note-probe')).toBeNull();
  });

  it("arrows move the selection, Enter opens; hover never selects", () => {
    const { props } = setup({ selectedId: "DEMO-1" });
    fireEvent.pointerEnter(titleOf("DEMO-2"));
    fireEvent.mouseOver(titleOf("DEMO-2"));
    expect(props.onSelect).not.toHaveBeenCalled();
    fireEvent.keyDown(titleOf("DEMO-1"), { key: "ArrowDown" });
    expect(props.onSelect).toHaveBeenLastCalledWith("DEMO-2");
    fireEvent.keyDown(titleOf("DEMO-1"), { key: "ArrowRight" });
    expect(props.onSelect).toHaveBeenLastCalledWith("DEMO-3");
    fireEvent.keyDown(titleOf("DEMO-1"), { key: "Enter" });
    expect(props.onOpen).toHaveBeenCalledWith("DEMO-1");
  });

  it("the first click selects, a click on the selected card opens", () => {
    const { props, rerender } = setup();
    fireEvent.click(titleOf("DEMO-2"));
    expect(props.onSelect).toHaveBeenCalledWith("DEMO-2");
    rerender(<Board {...props} selectedId="DEMO-2" />);
    fireEvent.click(titleOf("DEMO-2"));
    expect(props.onOpen).toHaveBeenCalledWith("DEMO-2");
  });

  it("Show more (n left) calls onMore", () => {
    const { props } = setup({ columns: [column("open", [card("DEMO-1")], { total: 54 })] });
    fireEvent.click(screen.getByRole("button", { name: "Show more (53 left)" }));
    expect(props.onMore).toHaveBeenCalledWith("open");
  });

  it("Show more (n left) counts the cards that are one of the total: a placeholder and a card kept after it stopped matching are not", () => {
    // 50 match: 48 loaded, one that stopped matching (kept in place) and the placeholder of one that moved.
    const cards = [...Array.from({ length: 48 }, (_, i) => card(`DEMO-${i + 1}`)), card("DEMO-60", { left: true }), card("DEMO-61", { moved: "In progress" })];
    const { props } = setup({ columns: [column("open", cards, { total: 50 })] });
    fireEvent.click(screen.getByRole("button", { name: "Show more (2 left)" }));
    expect(props.onMore).toHaveBeenCalledWith("open");
  });

  it("no Show more when every card of the total is loaded, a kept card or not", () => {
    const { container } = setup({ columns: [column("open", [card("DEMO-1"), card("DEMO-2", { left: true })], { total: 1 })] });
    expect(container.querySelector(".ah-bcol__body > .ah-btn")).toBeNull();
  });

  it("an empty column says No tasks; the head counts and collapses", () => {
    const { props, container } = setup();
    expect(colEl(container, "blocked").textContent).toContain("No tasks");
    expect(colEl(container, "open").querySelector(".ah-bcol__count")!.textContent).toBe("2");
    fireEvent.click(screen.getByRole("button", { name: "Collapse open" }));
    expect(props.onCollapse).toHaveBeenCalledWith("open", true);
    expect(colEl(container, "done").className).toContain("ah-bcol--collapsed");
    expect(colEl(container, "done").querySelector(".ah-bcol__body")).toBeNull();
  });

  it("a column the filter excludes counts a dash with the reason, never 0, and says so in its body", () => {
    const cols = columns().map((c) => (c.id === "done" ? { ...c, collapsed: false, excluded: true } : c));
    const { container } = setup({ columns: cols });
    const count = colEl(container, "done").querySelector(".ah-bcol__count")!;
    expect(count.textContent).toBe("–");
    expect(count.getAttribute("title")).toBe("The filter hides these tasks");
    expect(colEl(container, "done").getAttribute("aria-label")).toBe("done, the filter hides these tasks");
    expect(colEl(container, "done").textContent).toContain("The filter hides these tasks");
    expect(colEl(container, "done").textContent).not.toContain("No tasks");
  });

  it("a blockedBy card in the in_progress column keeps its lock line; waiting prints Waiting for you", () => {
    const { container } = setup({ columns: [column("in_progress", [card("DEMO-3", { blockedBy: "DEMO-9, DEMO-10" }), card("DEMO-4", { waiting: true }), card("DEMO-5")])] });
    expect(container.querySelector('[data-card="DEMO-3"] .ah-bcard__blocked')!.textContent).toBe("blocked byDEMO-9, DEMO-10");
    expect(container.querySelector('[data-card="DEMO-4"] .ah-bcard__foot')!.textContent).toBe("Waiting for you");
    expect(container.querySelector('[data-card="DEMO-5"] .ah-bcard__foot')).toBeNull();
  });

  it("one tab stop: only the selected (or first) card is tabbable; the selection is marked", () => {
    const { container } = setup({ selectedId: "DEMO-3" });
    const stops = [...container.querySelectorAll<HTMLElement>(".ah-bcard__title")].filter((b) => b.tabIndex === 0);
    expect(stops.map((b) => b.textContent)).toEqual(["Task DEMO-3"]);
    const sel = container.querySelector('[data-card="DEMO-3"]')!;
    expect(sel.getAttribute("aria-current")).toBe("true");
    expect(sel.className).toContain("ah-bcard--active");
  });

  it("another pane owning the selection draws the card without the active class", () => {
    const { container } = setup({ selectedId: "DEMO-3", active: false });
    const sel = container.querySelector('[data-card="DEMO-3"]')!;
    expect(sel.className).toContain("ah-bcard--selected");
    expect(sel.className).not.toContain("ah-bcard--active");
  });
});

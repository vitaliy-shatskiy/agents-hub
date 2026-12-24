// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { Board, boardColumnMax, boardColumnMin, type BoardCardData } from "./Board";
import { Tree } from "./Tree";

const card = (id: string): BoardCardData => ({ id, code: id, color: 1, work: false, title: `Task ${id}`, priority: "P2", waiting: false, blockedBy: null });

function board(onOpen = vi.fn()) {
  return render(
    <Board
      label="Board"
      layoutKey="test.board"
      columns={[
        { id: "open", cards: [card("DEMO-1")], total: 1, collapsed: false },
        { id: "done", cards: [], total: 0, collapsed: true },
      ]}
      selectedId={null}
      active
      onSelect={() => undefined}
      onOpen={onOpen}
      canDrop={() => true}
      onMove={() => undefined}
      onCollapse={() => undefined}
      onMore={() => undefined}
    />,
  );
}
const colEl = (id: string) => document.querySelector<HTMLElement>(`[data-column="${id}"]`)!;

describe("Board columns resize and are kept per browser", () => {
  it("a column's edge resizes it by keys, never under the minimum; the width is stored and comes back; Enter resets", () => {
    const { unmount } = board();
    expect(within(colEl("done")).queryByRole("separator")).toBeNull();
    const handle = within(colEl("open")).getByRole("separator");
    fireEvent.keyDown(handle, { key: "Home" });
    expect(colEl("open").style.width).toBe(`${boardColumnMin}px`);
    fireEvent.keyDown(handle, { key: "ArrowRight", shiftKey: true });
    expect(colEl("open").style.width).toBe(`${boardColumnMin + 64}px`);
    expect((JSON.parse(localStorage.getItem("aghub.layout.v1.test.board")!) as { w: unknown }).w).toEqual({ open: boardColumnMin + 64 });
    unmount();
    board();
    expect(colEl("open").style.width).toBe(`${boardColumnMin + 64}px`);
    fireEvent.keyDown(within(colEl("open")).getByRole("separator"), { key: "Enter" });
    expect(colEl("open").style.width).toBe("");
    expect(localStorage.getItem("aghub.layout.v1.test.board")).toBeNull();
  });

  it("a stored width outside 190-480 is clamped to the limits", () => {
    localStorage.setItem("aghub.layout.v1.test.board", JSON.stringify({ w: { open: 900 } }));
    const { unmount } = board();
    expect(colEl("open").style.width).toBe(`${boardColumnMax}px`);
    unmount();
    localStorage.setItem("aghub.layout.v1.test.board", JSON.stringify({ w: { open: 20 } }));
    board();
    expect(colEl("open").style.width).toBe(`${boardColumnMin}px`);
  });

  it("corrupted stored widths fall back to the flex rule", () => {
    localStorage.setItem("aghub.layout.v1.test.board", "[[[");
    board();
    expect(colEl("open").style.width).toBe("");
  });

  it("a card's Open button opens it with one click", () => {
    const onOpen = vi.fn();
    board(onOpen);
    const open = within(document.querySelector<HTMLElement>('[data-card="DEMO-1"]')!).getByRole("button", { name: "Open DEMO-1" });
    expect(open.getAttribute("title")).toBe("Open (Enter)");
    expect(open.querySelector("svg")).not.toBeNull();
    fireEvent.click(open);
    expect(onOpen).toHaveBeenCalledWith("DEMO-1");
  });
});

describe("Tree rows: an Open button only where the tree asks for one", () => {
  it("no Open button by default: a site tree row picks a view, it opens nothing", () => {
    render(<Tree label="Projects" nodes={[{ id: "p:DEMO", label: "DemoSandbox" }]} expanded={new Set()} onExpand={() => undefined} selectedId={null} onSelect={() => undefined} onOpen={() => undefined} />);
    expect(screen.queryByRole("button", { name: /^Open/ })).toBeNull();
  });

  it("with openButton a leaf opens with one click on it; a branch has none", () => {
    const onOpen = vi.fn();
    const onSelect = vi.fn();
    render(
      <Tree
        label="Projects"
        nodes={[{ id: "all", label: "All projects", children: [{ id: "p:DEMO", label: "DemoSandbox" }] }]}
        expanded={new Set(["all"])}
        onExpand={() => undefined}
        selectedId={null}
        onSelect={onSelect}
        onOpen={onOpen}
        openButton
      />,
    );
    const [branch, leaf] = screen.getAllByRole("treeitem");
    expect(within(branch!).queryByRole("button", { name: /^Open/ })).toBeNull();
    fireEvent.click(within(leaf!).getByRole("button", { name: /^Open/ }));
    expect(onSelect).toHaveBeenCalledWith("p:DEMO");
    expect(onOpen).toHaveBeenCalledWith(expect.objectContaining({ id: "p:DEMO" }));
  });
});

// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Minimap } from "./Minimap";

const world = { width: 3200, height: 2000 };
const viewport = { x: 0, y: 0, width: 1600, height: 1000 };
const nodes = [
  { id: "a", x: 100, y: 100, width: 200, height: 52 },
  { id: "b", x: 1600, y: 800, width: 200, height: 52, selected: true },
];

/** 160 px wide for a 3200 px world (0.05) inside a 1 px border: the button is 162 x 102 at (10, 20), so the
 * drawing starts at (11, 21). */
function box(el: HTMLElement) {
  el.getBoundingClientRect = () => ({ left: 10, top: 20, right: 172, bottom: 122, width: 162, height: 102, x: 10, y: 20, toJSON: () => ({}) });
}

describe("Minimap", () => {
  it("is hidden when the world fits the view", () => {
    const { container, rerender } = render(<Minimap world={{ width: 1600, height: 1000 }} viewport={viewport} nodes={nodes} onMove={vi.fn()} />);
    expect(container.querySelector(".ah-minimap")).toBeNull();
    rerender(<Minimap world={{ width: 1000, height: 800 }} viewport={viewport} nodes={nodes} onMove={vi.fn()} />);
    expect(container.querySelector(".ah-minimap")).toBeNull();
    rerender(<Minimap world={world} viewport={viewport} nodes={nodes} onMove={vi.fn()} />);
    expect(container.querySelector(".ah-minimap")).not.toBeNull();
  });

  it("shows when the world is taller or wider than the view alone", () => {
    const { container } = render(<Minimap world={{ width: 1600, height: 1001 }} viewport={viewport} nodes={[]} onMove={vi.fn()} />);
    expect(container.querySelector(".ah-minimap")).not.toBeNull();
  });

  it("is one button with a name that says the arrows move the view, 160 px wide by default", () => {
    render(<Minimap world={world} viewport={viewport} nodes={nodes} onMove={vi.fn()} />);
    const button = screen.getByRole("button", { name: /arrow keys move the view/i });
    expect(button.style.width).toBe("162px");
    expect(button.style.height).toBe("102px");
  });

  it("draws nodes as rectangles of at least 2 px, the selected one marked, and the view on the half-pixel grid", () => {
    const { container } = render(<Minimap world={world} viewport={viewport} nodes={[...nodes, { x: 10, y: 10, width: 4, height: 4 }]} onMove={vi.fn()} />);
    const rects = [...container.querySelectorAll("rect.ah-minimap__node")];
    expect(rects.map((r) => [r.getAttribute("x"), r.getAttribute("y"), r.getAttribute("width"), r.getAttribute("height")])).toEqual([
      ["5", "5", "10", "3"],
      ["80", "40", "10", "3"],
      ["1", "1", "2", "2"],
    ]);
    expect(rects[1]!.getAttribute("class")).toContain("ah-minimap__node--selected");
    expect(rects[0]!.getAttribute("class")).not.toContain("ah-minimap__node--selected");
    const view = container.querySelector("rect.ah-minimap__view")!;
    expect([view.getAttribute("x"), view.getAttribute("y"), view.getAttribute("width"), view.getAttribute("height")]).toEqual(["0.5", "0.5", "79", "49"]);
  });

  it("a click centres the view on the point, in whole canvas pixels", () => {
    const onMove = vi.fn();
    render(<Minimap world={world} viewport={viewport} nodes={nodes} onMove={onMove} />);
    const button = screen.getByRole("button");
    box(button);
    // (111, 71) on screen = (100, 50) on the drawing = (2000, 1000) on the canvas; the view is 1600 x 1000.
    fireEvent.pointerDown(button, { clientX: 111, clientY: 71 });
    expect(onMove).toHaveBeenLastCalledWith({ x: 1200, y: 500 });
  });

  it("keeps the view inside the world", () => {
    const onMove = vi.fn();
    render(<Minimap world={world} viewport={viewport} nodes={nodes} onMove={onMove} />);
    const button = screen.getByRole("button");
    box(button);
    fireEvent.pointerDown(button, { clientX: 11, clientY: 21 });
    expect(onMove).toHaveBeenLastCalledWith({ x: 0, y: 0 });
    fireEvent.pointerDown(button, { clientX: 171, clientY: 121 });
    expect(onMove).toHaveBeenLastCalledWith({ x: 1600, y: 1000 });
  });

  it("dragging keeps moving the view until the pointer is released", () => {
    const onMove = vi.fn();
    render(<Minimap world={world} viewport={viewport} nodes={nodes} onMove={onMove} />);
    const button = screen.getByRole("button");
    box(button);
    fireEvent.pointerDown(button, { clientX: 91, clientY: 71 });
    fireEvent.pointerMove(window, { clientX: 111, clientY: 71 });
    expect(onMove).toHaveBeenCalledTimes(2);
    fireEvent.pointerUp(window);
    fireEvent.pointerMove(window, { clientX: 131, clientY: 71 });
    expect(onMove).toHaveBeenCalledTimes(2);
  });

  it("the arrows move the view by a tenth of the canvas, in whole pixels", async () => {
    const onMove = vi.fn();
    render(<Minimap world={world} viewport={{ x: 400, y: 300, width: 1600, height: 1000 }} nodes={nodes} onMove={onMove} />);
    screen.getByRole("button").focus();
    await userEvent.keyboard("{ArrowRight}");
    expect(onMove).toHaveBeenLastCalledWith({ x: 720, y: 300 });
    await userEvent.keyboard("{ArrowLeft}");
    expect(onMove).toHaveBeenLastCalledWith({ x: 80, y: 300 });
    await userEvent.keyboard("{ArrowDown}");
    expect(onMove).toHaveBeenLastCalledWith({ x: 400, y: 500 });
    await userEvent.keyboard("{ArrowUp}");
    expect(onMove).toHaveBeenLastCalledWith({ x: 400, y: 100 });
    for (const call of onMove.mock.calls) for (const v of Object.values(call[0] as Record<string, number>)) expect(Number.isInteger(v)).toBe(true);
  });

  it("Enter and Space do nothing: a click without a pointer has no place to centre on", async () => {
    const onMove = vi.fn();
    render(<Minimap world={world} viewport={viewport} nodes={nodes} onMove={onMove} />);
    screen.getByRole("button").focus();
    await userEvent.keyboard("{Enter} ");
    expect(onMove).not.toHaveBeenCalled();
  });

  it("the width follows the prop and the height the aspect ratio", () => {
    render(<Minimap world={world} viewport={viewport} nodes={[]} onMove={vi.fn()} width={320} />);
    const button = screen.getByRole("button");
    expect([button.style.width, button.style.height]).toEqual(["322px", "202px"]);
  });
});

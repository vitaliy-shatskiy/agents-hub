// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { SplitPane } from "./SplitPane";

describe("SplitPane", () => {
  function Host({ sized = "first" as "first" | "second", direction = "row" as "row" | "column" }) {
    const [size, setSize] = useState(320);
    return <SplitPane direction={direction} sized={sized} size={size} min={160} max={640} onSize={setSize} onReset={() => setSize(320)} first={<p>a</p>} second={<p>b</p>} />;
  }
  const handle = () => screen.getByRole("separator");

  it("the separator carries the current value; arrows move by 16, Shift by 64, Home and End hit the bounds, Enter resets", () => {
    render(<Host />);
    expect(handle().getAttribute("aria-valuenow")).toBe("320");
    fireEvent.keyDown(handle(), { key: "ArrowRight" });
    expect(handle().getAttribute("aria-valuenow")).toBe("336");
    fireEvent.keyDown(handle(), { key: "ArrowLeft", shiftKey: true });
    expect(handle().getAttribute("aria-valuenow")).toBe("272");
    fireEvent.keyDown(handle(), { key: "Home" });
    expect(handle().getAttribute("aria-valuenow")).toBe("160");
    fireEvent.keyDown(handle(), { key: "End" });
    expect(handle().getAttribute("aria-valuenow")).toBe("640");
    fireEvent.keyDown(handle(), { key: "Enter" });
    expect(handle().getAttribute("aria-valuenow")).toBe("320");
  });

  it("the size never leaves min and max", () => {
    render(<Host />);
    for (let i = 0; i < 40; i++) fireEvent.keyDown(handle(), { key: "ArrowLeft", shiftKey: true });
    expect(handle().getAttribute("aria-valuenow")).toBe("160");
  });

  it("a pointer drag resizes; for the second pane the direction is reversed", () => {
    const { container } = render(<Host sized="second" />);
    fireEvent.pointerDown(handle(), { clientX: 500, clientY: 0, pointerId: 1 });
    fireEvent.pointerMove(window, { clientX: 450, clientY: 0, pointerId: 1, buttons: 1 });
    expect(handle().getAttribute("aria-valuenow")).toBe("370");
    expect(handle().className).toContain("ah-split__handle--dragging");
    fireEvent.pointerUp(window, { clientX: 450, clientY: 0, pointerId: 1 });
    expect(handle().className).not.toContain("dragging");
    const panes = container.querySelectorAll<HTMLElement>(".ah-split__pane");
    expect(panes[1]!.style.width).toBe("370px");
  });

  it("a drag reports live steps and one final size; a pointercancel or a move with no button down ends it", () => {
    const calls: [number, boolean | undefined][] = [];
    render(<SplitPane direction="row" sized="first" size={320} min={160} max={640} onSize={(n, live) => calls.push([n, live])} onReset={() => undefined} first={<p>a</p>} second={<p>b</p>} />);
    fireEvent.pointerDown(handle(), { clientX: 500, clientY: 0, pointerId: 1 });
    fireEvent.pointerMove(window, { clientX: 520, clientY: 0, pointerId: 1, buttons: 1 });
    fireEvent.pointerMove(window, { clientX: 530, clientY: 0, pointerId: 1, buttons: 0 });
    expect(calls).toEqual([
      [340, true],
      [340, undefined],
    ]);
    expect(document.documentElement.classList.contains("ah-resizing")).toBe(false);
    fireEvent.pointerMove(window, { clientX: 560, clientY: 0, pointerId: 1, buttons: 1 });
    expect(calls).toHaveLength(2);
    fireEvent.pointerDown(handle(), { clientX: 500, clientY: 0, pointerId: 1 });
    fireEvent.pointerMove(window, { clientX: 510, clientY: 0, pointerId: 1, buttons: 1 });
    fireEvent.pointerCancel(window, { pointerId: 1 });
    expect(calls.slice(2)).toEqual([
      [330, true],
      [330, undefined],
    ]);
  });

  it("column direction uses height and the vertical arrows", () => {
    const { container } = render(<Host direction="column" />);
    expect(container.querySelector(".ah-split--column")).not.toBeNull();
    expect(handle().getAttribute("aria-orientation")).toBe("horizontal");
    fireEvent.keyDown(handle(), { key: "ArrowDown" });
    expect(container.querySelector<HTMLElement>(".ah-split__pane--first")!.style.height).toBe("336px");
  });
});

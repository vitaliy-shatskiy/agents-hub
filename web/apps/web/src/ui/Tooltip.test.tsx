import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TooltipLayer, tipChars, tipDelayMs, tipFor, tipOutMs, tipWarmMs } from "./Tooltip";

describe("TooltipLayer (the kit's layer)", () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it("the kit's timings: 400 ms in, 300 ms warm, 100 ms out", () => {
    expect([tipDelayMs, tipWarmMs, tipOutMs, tipChars]).toEqual([400, 300, 100, 400]);
  });

  it("an icon button shows its name after the delay, not before; leaving hides it after the out delay", () => {
    render(
      <>
        <button type="button" aria-label="Close the tab">
          <svg />
        </button>
        <p>plain</p>
        <TooltipLayer />
      </>,
    );
    fireEvent.pointerOver(screen.getByRole("button"));
    act(() => {
      vi.advanceTimersByTime(tipDelayMs - 50);
    });
    expect(screen.queryByRole("tooltip")).toBeNull();
    act(() => {
      vi.advanceTimersByTime(60);
    });
    expect(screen.getByRole("tooltip").textContent).toBe("Close the tab");
    fireEvent.pointerOver(screen.getByText("plain"));
    expect(screen.getByRole("tooltip")).toBeTruthy();
    act(() => {
      vi.advanceTimersByTime(tipOutMs + 10);
    });
    expect(screen.queryByRole("tooltip")).toBeNull();
  });

  it("warm: right after one tooltip hides, the next shows at once", () => {
    render(
      <>
        <span title="first">a</span>
        <span title="second">b</span>
        <p>plain</p>
        <TooltipLayer />
      </>,
    );
    fireEvent.pointerOver(screen.getByText("a"));
    act(() => {
      vi.advanceTimersByTime(tipDelayMs + 10);
    });
    expect(screen.getByRole("tooltip").textContent).toBe("first");
    fireEvent.pointerOver(screen.getByText("plain"));
    act(() => {
      vi.advanceTimersByTime(tipOutMs + 10);
    });
    expect(screen.queryByRole("tooltip")).toBeNull();
    fireEvent.pointerOver(screen.getByText("b"));
    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(screen.getByRole("tooltip").textContent).toBe("second");
  });

  it("while shown the title moves to data-tip (no second browser tooltip); a press hides it and puts the title back", () => {
    render(
      <>
        <span className="ah-chip" title="Status: open">
          open
        </span>
        <TooltipLayer />
      </>,
    );
    const chip = screen.getByText("open");
    fireEvent.pointerOver(chip);
    act(() => {
      vi.advanceTimersByTime(tipDelayMs + 10);
    });
    expect(screen.getByRole("tooltip").textContent).toBe("Status: open");
    expect(chip.getAttribute("title")).toBeNull();
    expect(chip.dataset.tip).toBe("Status: open");
    fireEvent.pointerDown(chip);
    expect(screen.queryByRole("tooltip")).toBeNull();
    expect(chip.getAttribute("title")).toBe("Status: open");
  });

  it("an element renamed while its tooltip shows: the tooltip says the new name and hiding keeps the new title", async () => {
    const view = render(
      <>
        <button type="button" title="Show the minimap">
          m
        </button>
        <TooltipLayer />
      </>,
    );
    const btn = screen.getByRole("button");
    fireEvent.pointerOver(btn);
    act(() => {
      vi.advanceTimersByTime(tipDelayMs + 10);
    });
    expect(screen.getByRole("tooltip").textContent).toBe("Show the minimap");
    view.rerender(
      <>
        <button type="button" title="Hide the minimap">
          m
        </button>
        <TooltipLayer />
      </>,
    );
    // The observer's callback is a microtask.
    await actAsync(() => undefined);
    expect(screen.getByRole("tooltip").textContent).toBe("Hide the minimap");
    fireEvent.pointerDown(btn);
    expect(btn.getAttribute("title")).toBe("Hide the minimap");
  });

  it("Esc hides it", () => {
    render(
      <>
        <span title="Status: open">open</span>
        <TooltipLayer />
      </>,
    );
    fireEvent.pointerOver(screen.getByText("open"));
    act(() => {
      vi.advanceTimersByTime(tipDelayMs + 10);
    });
    fireEvent.keyDown(document, { key: "Escape" });
    expect(screen.queryByRole("tooltip")).toBeNull();
  });
});

describe("tipFor", () => {
  const cutBy = (el: HTMLElement) => {
    el.style.textOverflow = "ellipsis";
    Object.defineProperty(el, "clientWidth", { value: 50 });
    Object.defineProperty(el, "scrollWidth", { value: 200 });
  };

  it("text cut by an ellipsis says its whole text, at most 400 characters", () => {
    render(
      <>
        <span>A very long fact text that the cell cuts</span>
        <span>{"x".repeat(500)}</span>
      </>,
    );
    const el = screen.getByText(/very long/);
    cutBy(el);
    expect(tipFor(el)?.text).toBe("A very long fact text that the cell cuts");
    const long = screen.getByText(/^x+$/);
    cutBy(long);
    expect(tipFor(long)?.text.length).toBe(400);
  });

  it("a cut label inside a button with a title says the button's title (a column header's Column.title)", () => {
    render(
      <button type="button" title="Source: the file, page, commit or card the fact cites">
        <span className="ah-th__label">Source</span>
      </button>,
    );
    const label = screen.getByText("Source");
    cutBy(label);
    expect(tipFor(label)).toEqual({ el: screen.getByRole("button"), text: "Source: the file, page, commit or card the fact cites" });
  });

  it("text that fits and is no control says nothing", () => {
    render(<span>short</span>);
    expect(tipFor(screen.getByText("short"))).toBeNull();
  });

  it('data-tip wins over the name; data-tip="" opts out', () => {
    render(
      <>
        <button type="button" aria-label="Open" data-tip="Double-click or Enter to open">
          <svg />
        </button>
        <div title="outer">
          <div data-tip="">
            <span>quiet</span>
          </div>
        </div>
      </>,
    );
    expect(tipFor(screen.getByRole("button"))?.text).toBe("Double-click or Enter to open");
    expect(tipFor(screen.getByText("quiet"))).toBeNull();
  });
});

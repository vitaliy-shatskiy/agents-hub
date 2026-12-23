// @vitest-environment jsdom
import { act, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Skeleton } from "./Skeleton";

describe("Skeleton", () => {
  afterEach(() => vi.useRealTimers());

  it("is a busy status named for what loads, with one row per row asked", () => {
    const { container } = render(<Skeleton rows={4} label="Loading tasks" />);
    const root = screen.getByRole("status", { name: "Loading tasks" });
    expect(root.getAttribute("aria-busy")).toBe("true");
    expect(root.className).toBe("ah-skeleton ah-skeleton--table");
    expect(container.querySelectorAll(".ah-skeleton__row")).toHaveLength(4);
  });

  it("the tree variant has a box and a bar per row; the block variant one sized bar", () => {
    const { container, rerender } = render(<Skeleton variant="tree" rows={3} />);
    expect(container.querySelectorAll(".ah-skeleton__box")).toHaveLength(3);
    rerender(<Skeleton variant="block" width={200} height={40} />);
    const block = container.querySelector(".ah-skeleton__block") as HTMLElement;
    expect(block.style.width).toBe("200px");
    expect(block.style.height).toBe("40px");
  });

  it("bar widths do not change between renders", () => {
    const { container, rerender } = render(<Skeleton rows={5} />);
    const widths = () => [...container.querySelectorAll<HTMLElement>(".ah-skeleton__bar")].map((b) => b.style.width);
    const first = widths();
    rerender(<Skeleton rows={5} />);
    expect(widths()).toEqual(first);
  });

  it("with a delay it shows nothing until the delay has passed", () => {
    vi.useFakeTimers();
    render(<Skeleton delay={300} />);
    expect(screen.queryByRole("status")).toBeNull();
    act(() => {
      vi.advanceTimersByTime(299);
    });
    expect(screen.queryByRole("status")).toBeNull();
    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(screen.getByRole("status")).toBeTruthy();
  });
});

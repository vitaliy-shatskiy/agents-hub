// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { ZoomControls } from "./ZoomControls";

const levels = [
  { id: "far", label: "Far", title: "Top 3 of each column" },
  { id: "middle", label: "Middle" },
  { id: "near", label: "Near" },
];

function setup(level: string, extra: { onFit?: () => void; column?: boolean } = {}) {
  const onLevel = vi.fn();
  render(<ZoomControls levels={levels} level={level} onLevel={onLevel} {...extra} />);
  return { onLevel };
}

describe("ZoomControls", () => {
  it("is a group of three cells: out, the level, in", () => {
    setup("middle");
    expect(screen.getByRole("group", { name: "Zoom" })).toBeTruthy();
    expect(screen.getAllByRole("button").map((b) => b.getAttribute("aria-label"))).toEqual(["Zoom out: Far", "Zoom in: Near"]);
  });

  it("the middle cell is a status with the level word, not a button, and its title", () => {
    setup("far");
    const status = screen.getByRole("status");
    expect(status.textContent).toBe("Far");
    expect(status.tagName).toBe("SPAN");
    expect(status.getAttribute("title")).toBe("Top 3 of each column");
    expect(status.className).toContain("ah-zoom__level");
  });

  it("out and in name the level they lead to, and leave to it", async () => {
    const { onLevel } = setup("middle");
    await userEvent.click(screen.getByRole("button", { name: "Zoom out: Far" }));
    expect(onLevel).toHaveBeenLastCalledWith("far");
    await userEvent.click(screen.getByRole("button", { name: "Zoom in: Near" }));
    expect(onLevel).toHaveBeenLastCalledWith("near");
  });

  it("out is disabled at the first level and in at the last, and name no level there", async () => {
    const { onLevel } = setup("far");
    const out = screen.getByRole<HTMLButtonElement>("button", { name: "Zoom out" });
    expect(out.disabled).toBe(true);
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Zoom in: Middle" }).disabled).toBe(false);
    await userEvent.click(out);
    expect(onLevel).not.toHaveBeenCalled();
  });

  it("in is disabled at the last level", () => {
    setup("near");
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Zoom in" }).disabled).toBe(true);
    expect(screen.getByRole<HTMLButtonElement>("button", { name: "Zoom out: Middle" }).disabled).toBe(false);
  });

  it("Fit calls onFit; without onFit there is no Fit button", async () => {
    const onFit = vi.fn();
    const { unmount } = render(<ZoomControls levels={levels} level="middle" onLevel={vi.fn()} onFit={onFit} />);
    await userEvent.click(screen.getByRole("button", { name: "Fit to screen" }));
    expect(onFit).toHaveBeenCalledTimes(1);
    unmount();
    setup("middle");
    expect(screen.queryByRole("button", { name: "Fit to screen" })).toBeNull();
  });

  it("column lays the cells out vertically", () => {
    setup("middle", { column: true });
    expect(screen.getByRole("group").className).toContain("ah-zoom--column");
  });

  it("binds no key of its own: Ctrl and + - 0 and F reach nobody", async () => {
    const { onLevel } = setup("middle", { onFit: vi.fn() });
    screen.getAllByRole("button")[0]!.focus();
    await userEvent.keyboard("{Control>}{+}{-}{0}{/Control}f+-");
    expect(onLevel).not.toHaveBeenCalled();
  });
});

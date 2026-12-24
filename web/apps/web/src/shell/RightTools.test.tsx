// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { RightColumn, type RightTool } from "./RightTools";

afterEach(cleanup);

function Column() {
  const [inspector, setInspector] = useState(true);
  const [activity, setActivity] = useState(true);
  const tools: RightTool[] = [
    { id: "inspector", icon: "info", label: "Inspector", open: inspector, onOpen: setInspector },
    { id: "activity", icon: "activity", label: "Activity", open: activity, onOpen: setActivity },
  ];
  return (
    <RightColumn tools={tools} screen="tasks">
      {inspector && <section aria-label="Inspector" />}
      {activity && <section aria-label="Activity" />}
    </RightColumn>
  );
}

describe("RightColumn (frames Main, Facts, Graph: the right tool stripe)", () => {
  it("a button per tool window, pressed while the window is open; a press closes and opens it", () => {
    render(<Column />);
    const stripe = screen.getByRole("navigation", { name: "Right tool windows" });
    const [inspector, activity] = [...stripe.querySelectorAll("button")];
    expect(inspector!.getAttribute("aria-pressed")).toBe("true");
    expect(activity!.getAttribute("aria-pressed")).toBe("true");
    fireEvent.click(activity!);
    expect(activity!.getAttribute("aria-pressed")).toBe("false");
    expect(screen.queryByRole("region", { name: "Activity" })).toBeNull();
    expect(screen.getByRole("region", { name: "Inspector" })).toBeTruthy();
    fireEvent.click(activity!);
    expect(screen.getByRole("region", { name: "Activity" })).toBeTruthy();
  });

  it("with every window closed the column is the stripe alone", () => {
    const { container } = render(<Column />);
    for (const b of screen.getByRole("navigation", { name: "Right tool windows" }).querySelectorAll("button")) fireEvent.click(b);
    expect(container.querySelector(".ah-right__panes")).toBeNull();
    expect(container.querySelector(".ah-right--closed > nav.ah-stripe")).not.toBeNull();
  });

  it("an overlay without tools: no stripe, Escape closes it, the focus goes back to where it was", () => {
    const onClose = vi.fn();
    const sheet = (
      <RightColumn tools={[]} overlay screen="tasks" onClose={onClose}>
        <button type="button">In the sheet</button>
      </RightColumn>
    );
    const page = (open: boolean) => (
      <>
        <button type="button">A task</button>
        {open && sheet}
      </>
    );
    const { rerender } = render(page(false));
    screen.getByRole("button", { name: "A task" }).focus();
    rerender(page(true));
    expect(screen.queryByRole("navigation", { name: "Right tool windows" })).toBeNull();
    screen.getByRole("button", { name: "In the sheet" }).focus();
    fireEvent.keyDown(document.activeElement!, { key: "Escape" });
    expect(onClose).toHaveBeenCalledOnce();
    rerender(page(false));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "A task" }));
  });
});

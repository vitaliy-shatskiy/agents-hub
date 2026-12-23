// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it } from "vitest";
import { RightColumn, type RightTool } from "./RightTools";

afterEach(cleanup);

function Column({ overlay }: { overlay?: boolean }) {
  const [inspector, setInspector] = useState(true);
  const [activity, setActivity] = useState(true);
  const tools: RightTool[] = [
    { id: "inspector", icon: "info", label: "Inspector", open: inspector, onOpen: setInspector },
    { id: "activity", icon: "activity", label: "Activity", open: activity, onOpen: setActivity },
  ];
  return (
    <RightColumn tools={tools} overlay={overlay} screen="tasks">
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

  it("an overlay draws the windows and no stripe", () => {
    const { container } = render(<Column overlay />);
    expect(screen.queryByRole("navigation", { name: "Right tool windows" })).toBeNull();
    expect(container.querySelector(".ah-right__panes.ah-overlay")).not.toBeNull();
  });
});

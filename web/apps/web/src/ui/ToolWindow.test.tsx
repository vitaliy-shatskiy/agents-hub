// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ToolWindow } from "./ToolWindow";

describe("ToolWindow", () => {
  it("collapsed shows the summary and drops body, actions and footer", () => {
    const { container } = render(
      <ToolWindow title="Waiting for you" icon="user-hourglass" tone="warning" count={0} collapsible collapsed summary="Nothing is waiting" actions={<span>act</span>} footer={<span>foot</span>}>
        <p>body</p>
      </ToolWindow>,
    );
    expect(container.querySelector(".ah-island--collapsed")).not.toBeNull();
    expect(container.querySelector(".ah-island__summary")!.textContent).toBe("Nothing is waiting");
    expect(container.querySelector(".ah-island__body")).toBeNull();
    expect(container.querySelector(".ah-island__footer")).toBeNull();
    expect(container.querySelector(".ah-island__actions")).toBeNull();
    expect(container.querySelector(".ah-island__icon--warning")).not.toBeNull();
    expect(container.querySelector(".ah-badge--warning")!.textContent).toBe("0");
  });

  it("expanded shows body, actions and footer; the chevron reports the collapse", () => {
    const onCollapse = vi.fn();
    const { container } = render(
      <ToolWindow title="Tasks" collapsible collapsed={false} onCollapse={onCollapse} summary="s" actions={<span>act</span>} footer={<span>foot</span>}>
        <p>body</p>
      </ToolWindow>,
    );
    expect(container.querySelector(".ah-island__summary")).toBeNull();
    expect(screen.getByText("body")).toBeTruthy();
    expect(container.querySelector(".ah-island__footer")!.textContent).toBe("foot");
    fireEvent.click(screen.getByRole("button", { name: "Collapse Tasks" }));
    expect(onCollapse).toHaveBeenCalledWith(true);
  });

  it("uncontrolled it keeps its own state", () => {
    render(
      <ToolWindow title="Tasks" collapsible summary="Nothing is waiting">
        <p>body</p>
      </ToolWindow>,
    );
    fireEvent.click(screen.getByRole("button", { name: "Collapse Tasks" }));
    expect(screen.queryByText("body")).toBeNull();
    expect(screen.getByText("Nothing is waiting")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Expand Tasks" }));
    expect(screen.getByText("body")).toBeTruthy();
  });

  it("a click anywhere on the header row toggles; the header's own actions keep their clicks", () => {
    const onCollapse = vi.fn();
    const act = vi.fn();
    render(
      <ToolWindow
        title="Projects and views"
        collapsible
        onCollapse={onCollapse}
        actions={
          <button type="button" onClick={act}>
            act
          </button>
        }
      >
        <p>body</p>
      </ToolWindow>,
    );
    fireEvent.click(screen.getByRole("heading", { name: "Projects and views" }));
    expect(onCollapse).toHaveBeenLastCalledWith(true);
    expect(screen.queryByText("body")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Expand Projects and views" }));
    expect(onCollapse).toHaveBeenLastCalledWith(false);
    expect(onCollapse).toHaveBeenCalledTimes(2);
    fireEvent.click(screen.getByRole("button", { name: "act" }));
    expect(act).toHaveBeenCalledTimes(1);
    expect(onCollapse).toHaveBeenCalledTimes(2);
  });

  it("a label names the region and the chevron apart from the title", () => {
    render(
      <ToolWindow title="Tasks" label="Projects and views" collapsible>
        <p>body</p>
      </ToolWindow>,
    );
    expect(screen.getByRole("region", { name: "Projects and views" })).toBeTruthy();
    expect(screen.getByRole("heading", { name: "Tasks" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Collapse Projects and views" })).toBeTruthy();
  });
});

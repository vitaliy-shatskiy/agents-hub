// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { TabBar } from "./TabBar";

const tabs = [
  { id: "list", label: "Tasks" },
  { id: "dm-1", label: "First", code: "DEMO-1", color: 3, preview: true, closable: true },
  { id: "dm-2", label: "Second", code: "DEMO-2", color: 3, closable: true },
];

describe("TabBar", () => {
  it("marks the active tab with aria-selected and one tab stop", () => {
    render(<TabBar tabs={tabs} active="dm-2" onSelect={() => undefined} />);
    expect(screen.getAllByRole("tab").map((x) => x.getAttribute("aria-selected"))).toEqual(["false", "false", "true"]);
    expect(screen.getAllByRole("tab").map((x) => x.tabIndex)).toEqual([-1, -1, 0]);
  });

  it("a preview tab takes the italic class; a pinned one does not", () => {
    render(<TabBar tabs={tabs} active="list" onSelect={() => undefined} />);
    const [, preview, pinned] = screen.getAllByRole("tab");
    expect(preview!.className).toContain("ah-tab__main--preview");
    expect(pinned!.className).not.toContain("ah-tab__main--preview");
  });

  it("a record tab shows the project swatch, the code and the title", () => {
    const { container } = render(<TabBar tabs={tabs} active="list" onSelect={() => undefined} />);
    expect(container.querySelector(".ah-swatch.ah-project-3")).not.toBeNull();
    expect(container.querySelectorAll(".ah-tab__code")[0]!.textContent).toBe("DEMO-1");
  });

  it("click selects; the arrows move and activate; Ctrl+W closes a closable active tab", async () => {
    const onSelect = vi.fn();
    const onClose = vi.fn();
    render(<TabBar tabs={tabs} active="dm-1" onSelect={onSelect} onClose={onClose} />);
    await userEvent.click(screen.getByRole("tab", { name: /Second/ }));
    expect(onSelect).toHaveBeenLastCalledWith("dm-2");
    screen.getByRole("tab", { name: /First/ }).focus();
    await userEvent.keyboard("{ArrowRight}");
    expect(onSelect).toHaveBeenLastCalledWith("dm-2");
    await userEvent.keyboard("{Control>}w{/Control}");
    expect(onClose).toHaveBeenCalledExactlyOnceWith("dm-1");
    // Ctrl+W by its physical key on a Cyrillic layout.
    fireEvent.keyDown(screen.getByRole("tab", { name: /First/ }), { key: "ц", code: "KeyW", ctrlKey: true });
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("a permanent view cannot be closed by key and has no close button", async () => {
    const onClose = vi.fn();
    render(<TabBar tabs={tabs} active="list" onSelect={() => undefined} onClose={onClose} />);
    screen.getByRole("tab", { name: "Tasks" }).focus();
    await userEvent.keyboard("{Delete}");
    expect(onClose).not.toHaveBeenCalled();
    expect(screen.queryByRole("button", { name: "Close Tasks" })).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Close Second" }));
    expect(onClose).toHaveBeenCalledExactlyOnceWith("dm-2");
  });
});

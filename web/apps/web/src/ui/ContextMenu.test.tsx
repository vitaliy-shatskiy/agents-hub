// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { ContextMenu, type MenuSpec } from "./ContextMenu";

const items: MenuSpec[] = [{ id: "open", label: "Open", kbd: "Enter" }, { id: "copy", label: "Copy link", icon: "copy" }, { separator: true }, { id: "drop", label: "Drop", danger: true }];

describe("ContextMenu", () => {
  it("renders at the pointer and opens with the first item focused", async () => {
    render(<ContextMenu x={40} y={60} items={items} onSelect={() => undefined} onClose={() => undefined} />);
    const menu = await screen.findByRole("menu", { name: "Context menu" });
    expect((menu.parentElement!.parentElement as HTMLElement).style.left).toBe("40px");
    expect((menu.parentElement!.parentElement as HTMLElement).style.top).toBe("60px");
    expect(
      within(menu)
        .getAllByRole("menuitem")
        .map((i) => i.textContent),
    ).toEqual(["OpenEnter", "Copy link", "Drop"]);
    expect(document.activeElement).toBe(within(menu).getByRole("menuitem", { name: /^Open/ }));
    expect(menu.querySelectorAll(".ah-menu__sep")).toHaveLength(1);
  });

  it("grows upward from `bottom`", async () => {
    render(<ContextMenu x={45} bottom={29} items={items} onSelect={() => undefined} onClose={() => undefined} />);
    const box = (await screen.findByRole("menu")).parentElement!.parentElement as HTMLElement;
    expect(box.style.bottom).toBe("29px");
    expect(box.style.top).toBe("");
  });

  it("Enter picks the focused row and closes; the first click only selects, the second acts", async () => {
    const onSelect = vi.fn();
    const onClose = vi.fn();
    render(<ContextMenu x={0} y={0} items={items} onSelect={onSelect} onClose={onClose} />);
    await screen.findByRole("menu");
    await userEvent.keyboard("{ArrowDown}{Enter}");
    expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ id: "copy" }));
    expect(onClose).toHaveBeenCalledTimes(1);
    onSelect.mockClear();
    await userEvent.click(screen.getByRole("menuitem", { name: "Drop" }));
    expect(onSelect).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole("menuitem", { name: "Drop" }));
    expect(onSelect).toHaveBeenCalledWith(expect.objectContaining({ id: "drop" }));
  });

  it("Escape and a press outside close it; a press on `ignore` does not", async () => {
    const onClose = vi.fn();
    render(
      <div>
        <button type="button" id="gear">
          gear
        </button>
        <ContextMenu x={0} y={0} items={items} onSelect={() => undefined} onClose={onClose} ignore="#gear" />
      </div>,
    );
    await screen.findByRole("menu");
    fireEvent.mouseDown(screen.getByText("gear"));
    expect(onClose).not.toHaveBeenCalled();
    fireEvent.mouseDown(document.body);
    expect(onClose).toHaveBeenCalledTimes(1);
    await userEvent.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("closing returns focus to the row that had it", () => {
    function Host({ open }: { open: boolean }) {
      return (
        <div>
          <div tabIndex={0} data-testid="row" />
          <ContextMenu open={open} x={0} y={0} items={items} onSelect={() => undefined} onClose={() => undefined} />
        </div>
      );
    }
    const { rerender } = render(<Host open={false} />);
    screen.getByTestId("row").focus();
    rerender(<Host open />);
    expect(document.activeElement).not.toBe(screen.getByTestId("row"));
    rerender(<Host open={false} />);
    expect(document.activeElement).toBe(screen.getByTestId("row"));
  });

  it("renders nothing while closed", () => {
    const { container } = render(<ContextMenu open={false} x={0} y={0} items={items} onSelect={() => undefined} onClose={() => undefined} />);
    expect(container.innerHTML).toBe("");
  });
});

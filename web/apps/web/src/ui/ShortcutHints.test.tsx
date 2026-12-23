// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { FooterLine, ShortcutHints } from "./ShortcutHints";

describe("ShortcutHints", () => {
  it("draws a cap per key and a button for a hint that acts", async () => {
    const open = vi.fn();
    const { container } = render(
      <ShortcutHints
        items={[
          { keys: "Enter", label: "open", onClick: open },
          { keys: "↑ ↓", label: "move" },
        ]}
      />,
    );
    expect(container.querySelectorAll(".ah-hints > .ah-hints__item")).toHaveLength(2);
    expect(container.querySelectorAll(".ah-keys > .ah-kbd")).toHaveLength(2);
    expect(screen.getAllByRole("button")).toHaveLength(1);
    await userEvent.click(screen.getByRole("button", { name: /open/ }));
    expect(open).toHaveBeenCalledTimes(1);
  });

  it("draws nothing without hints", () => {
    const { container } = render(<ShortcutHints items={[]} />);
    expect(container.innerHTML).toBe("");
  });
});

describe("FooterLine", () => {
  it("puts the count first and the hints after it", () => {
    const { container } = render(<FooterLine text="46 of 46 · All projects" hints={[{ keys: "Enter", label: "open" }]} />);
    const line = container.querySelector(".ah-footline")!;
    expect([...line.children].map((c) => c.className)).toEqual(["ah-footline__text", "ah-footline__hints"]);
    expect(line.querySelector(".ah-footline__text")!.textContent).toBe("46 of 46 · All projects");
  });

  it("leaves out the hints a screen does not give", () => {
    const { container } = render(<FooterLine text="3 passkeys" />);
    expect(container.querySelector(".ah-footline__hints")).toBeNull();
  });
});

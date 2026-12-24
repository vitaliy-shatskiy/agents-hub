// @vitest-environment jsdom
import { useState } from "react";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeAll, describe, expect, it, vi } from "vitest";
import { Badge, Chip } from "./Chip";

describe("Chip", () => {
  // the token's sheet is not loaded here; a var() with no value computes to no shadow
  beforeAll(() => document.documentElement.style.setProperty("--border-contrast", "black"));

  it("is plain text with an icon and a word, tone class only when not neutral", () => {
    const { container, rerender } = render(<Chip>queued</Chip>);
    const chip = container.querySelector(".ah-chip") as HTMLElement;
    expect(chip.tagName).toBe("SPAN");
    expect(chip.className).toBe("ah-chip");
    expect(chip.querySelector("svg")).toBeTruthy();
    rerender(
      <Chip tone="warning" icon="time">
        waiting for review
      </Chip>,
    );
    expect(container.querySelector(".ah-chip")!.className).toBe("ah-chip ah-chip--warning");
  });

  it("with onClick it is a button; pressed sets aria-pressed", async () => {
    const onClick = vi.fn();
    render(
      <Chip onClick={onClick} pressed>
        Mismatches 1
      </Chip>,
    );
    const button = screen.getByRole("button", { name: "Mismatches 1" });
    expect(button.getAttribute("aria-pressed")).toBe("true");
    expect(button.className).toContain("ah-chip--btn");
    await userEvent.click(button);
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it("a toggle with no icon keeps its check mark's slot, shown only when pressed: toggling never moves its neighbours", async () => {
    const Toggle = () => {
      const [on, setOn] = useState(false);
      return (
        <Chip icon={false} pressed={on} onClick={() => setOn(!on)}>
          Title
        </Chip>
      );
    };
    render(<Toggle />);
    const button = screen.getByRole("button", { name: "Title" });
    const check = () => button.querySelector<HTMLElement>("[data-chip-check]")!;
    expect(button.getAttribute("aria-pressed")).toBe("false");
    expect(getComputedStyle(check()).visibility).toBe("hidden");
    await userEvent.click(button);
    expect(button.getAttribute("aria-pressed")).toBe("true");
    expect(getComputedStyle(check()).visibility).toBe("visible");
    expect(getComputedStyle(button).boxShadow).toBe(`${getComputedStyle(document.documentElement).color} 0px 0px 0px 2px inset`);
    await userEvent.keyboard("{Enter}");
    expect(button.getAttribute("aria-pressed")).toBe("false");
    expect(getComputedStyle(check()).visibility).toBe("hidden");
    expect(getComputedStyle(button).boxShadow).not.toContain("2px");
  });

  it("a toned toggle with its own icon keeps tone and icon when pressed; the outline says pressed", () => {
    const { rerender } = render(
      <Chip tone="warning" icon="time" pressed={false} onClick={() => undefined}>
        Late
      </Chip>,
    );
    const button = screen.getByRole("button", { name: "Late" });
    const iconBefore = button.querySelector("svg")!.innerHTML;
    rerender(
      <Chip tone="warning" icon="time" pressed onClick={() => undefined}>
        Late
      </Chip>,
    );
    expect(button.querySelectorAll("svg")).toHaveLength(1);
    expect(button.querySelector("svg")!.innerHTML).toBe(iconBefore);
    expect(button.querySelector("[data-chip-check]")).toBeNull();
    expect(getComputedStyle(button).boxShadow).toBe(`${getComputedStyle(document.documentElement).color} 0px 0px 0px 2px inset`);
  });

  it("the tag variant is the outlined mono capitals", () => {
    const { container } = render(<Chip variant="tag">fix</Chip>);
    expect(container.querySelector(".ah-tag")!.textContent).toBe("fix");
    expect(container.querySelector("svg")).toBeNull();
  });
});

describe("Badge", () => {
  it("is a count, toned only when asked, capped at 99+", () => {
    const { container, rerender } = render(
      <Badge tone="warning" label="2 warnings">
        {2}
      </Badge>,
    );
    const el = container.querySelector(".ah-badge") as HTMLElement;
    expect(el.className).toBe("ah-badge ah-badge--warning");
    expect(el.getAttribute("aria-label")).toBe("2 warnings");
    rerender(<Badge>{100}</Badge>);
    expect(container.textContent).toBe("99+");
    rerender(<Badge>{99}</Badge>);
    expect(container.textContent).toBe("99");
  });

  it("new is the pill (default text New); dot is named for assistive tech", () => {
    const { container, rerender } = render(<Badge variant="new" />);
    expect(container.querySelector(".ah-badge--new")!.textContent).toBe("New");
    rerender(<Badge variant="dot" label="new activity" />);
    expect(screen.getByRole("img", { name: "new activity" }).className).toContain("ah-badge--dot");
  });
});

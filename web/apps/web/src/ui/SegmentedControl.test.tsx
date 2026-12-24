// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { SegmentedControl } from "./SegmentedControl";

type Org = "all" | "personal" | "work";
const items: { id: Org; label: string; kbd?: string }[] = [
  { id: "all", label: "All" },
  { id: "personal", label: "Personal" },
  { id: "work", label: "Work", kbd: "W" },
];

function Harness({ start = "all" }: { start?: Org }) {
  const [value, setValue] = useState<Org>(start);
  return <SegmentedControl<Org> label="Organisation" items={items} value={value} onChange={(k) => setValue(k)} />;
}

const checked = () =>
  screen
    .getAllByRole("radio")
    .filter((r) => r.getAttribute("aria-checked") === "true")
    .map((r) => r.textContent);

describe("SegmentedControl", () => {
  it("is a radio group of its items; the current one is aria-checked and the one tab stop", () => {
    render(<Harness start="personal" />);
    expect(screen.getByRole("radiogroup", { name: "Organisation" })).toBeTruthy();
    expect(checked()).toEqual(["Personal"]);
    expect(
      screen
        .getAllByRole("radio")
        .filter((r) => r.tabIndex === 0)
        .map((r) => r.textContent),
    ).toEqual(["Personal"]);
  });

  it("the arrows move and choose, wrapping at the ends", async () => {
    render(<Harness />);
    screen.getByRole("radio", { name: "All" }).focus();
    await userEvent.keyboard("{ArrowRight}");
    expect(checked()).toEqual(["Personal"]);
    expect(document.activeElement).toBe(screen.getByRole("radio", { name: "Personal" }));
    await userEvent.keyboard("{ArrowDown}{ArrowRight}");
    expect(checked()).toEqual(["All"]);
    await userEvent.keyboard("{ArrowLeft}");
    expect(checked()).toEqual(["Work"]);
  });

  it("the chosen segment is outlined, not only tinted", async () => {
    // the token's sheet is not loaded here; a var() with no value computes to no shadow
    document.documentElement.style.setProperty("--border-contrast", "black");
    document.documentElement.style.color = "black"; // read back as the computed colour the outline must have
    render(<Harness />);
    const shadow = (name: string) => getComputedStyle(screen.getByRole("radio", { name })).boxShadow;
    expect(shadow("All")).toBe(`${getComputedStyle(document.documentElement).color} 0px 0px 0px 1px inset`);
    expect(shadow("Work")).not.toContain("inset");
    await userEvent.click(screen.getByRole("radio", { name: "Work" }));
    expect(shadow("Work")).toBe(`${getComputedStyle(document.documentElement).color} 0px 0px 0px 1px inset`);
    expect(shadow("All")).not.toContain("inset");
  });

  it("a click chooses; a shortcut key is the tooltip and aria-keyshortcuts", async () => {
    render(<Harness />);
    await userEvent.click(screen.getByRole("radio", { name: "Work" }));
    expect(checked()).toEqual(["Work"]);
    const work = screen.getByRole("radio", { name: "Work" });
    expect(work.getAttribute("aria-keyshortcuts")).toBe("W");
    expect(work.getAttribute("title")).toBe("Work (W)");
  });
});

// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ProjectBadge, WorkMarker } from "./ProjectBadge";

describe("ProjectBadge", () => {
  it("the swatch carries the colour slot's class", () => {
    const { container } = render(<ProjectBadge color={3} code="DEMO" />);
    const swatch = container.querySelector(".ah-swatch") as HTMLElement;
    expect(swatch.className).toBe("ah-swatch ah-project-3");
    expect(swatch.getAttribute("aria-hidden")).toBe("true");
    expect(container.querySelector(".ah-project__code")!.textContent).toBe("DEMO");
  });

  it("no colour is a neutral square; a slot outside 1 to 8 is clamped", () => {
    const { container, rerender } = render(<ProjectBadge color={null} code="DEMO" />);
    expect(container.querySelector(".ah-swatch")!.className).toBe("ah-swatch");
    rerender(<ProjectBadge color={9} code="DEMO" />);
    expect(container.querySelector(".ah-swatch")!.className).toBe("ah-swatch ah-project-8");
  });

  it("short shows only the key and puts the name in the tooltip; otherwise both print", () => {
    const { container, rerender } = render(<ProjectBadge color={1} code="DEMO" name="Agents Hub" short />);
    expect(container.querySelector(".ah-project__name")).toBeNull();
    expect(container.querySelector(".ah-project")!.getAttribute("title")).toBe("Agents Hub");
    rerender(<ProjectBadge color={1} code="DEMO" name="Agents Hub" />);
    expect(container.querySelector(".ah-project__name")!.textContent).toBe("Agents Hub");
  });

  it("work adds the Work chip, and only then", () => {
    const { container, rerender } = render(<ProjectBadge color={2} code="DEMO" />);
    expect(container.querySelector(".ah-work")).toBeNull();
    rerender(<ProjectBadge color={2} code="DEMO" work />);
    const chip = container.querySelector(".ah-work") as HTMLElement;
    expect(chip.textContent).toBe("Work");
    expect(chip.querySelector("svg")).toBeTruthy();
  });

  it("WorkMarker alone is the neutral chip", () => {
    render(<WorkMarker />);
    expect(screen.getByText("Work").closest(".ah-chip")!.className).toContain("ah-work");
  });
});

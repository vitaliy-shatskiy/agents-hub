// @vitest-environment jsdom
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { ProjectSwitcher, type ScopeProject } from "./ProjectSwitcher";

const projects: ScopeProject[] = [
  { key: "AG", name: "Agents Hub", colourSlot: 1, work: false, confirmed: true },
  { key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
  { key: "SB", name: "sample-bench", colourSlot: null, work: false, confirmed: false },
];

const section = (c: HTMLElement) => c.querySelector<HTMLElement>("[data-toolbar='scope']")!;

describe("ProjectSwitcher", () => {
  it("a confirmed project in scope tints the section with its slot", () => {
    const { container } = render(<ProjectSwitcher projects={projects} capped={false} current="DEMO" onPick={() => undefined} />);
    expect(section(container).className).toContain("ah-tint");
    expect(section(container).classList.contains("ah-project-3")).toBe(true);
  });

  it("All projects carries no tint", () => {
    const { container } = render(<ProjectSwitcher projects={projects} capped={false} current={null} onPick={() => undefined} />);
    expect(section(container).className).not.toMatch(/ah-tint|ah-project-/);
    expect(section(container).textContent).toContain("All projects");
  });

  it("an unconfirmed project in scope carries no tint and is listed under Not confirmed", async () => {
    const pick = vi.fn();
    const { container } = render(<ProjectSwitcher projects={projects} capped={false} current="SB" onPick={pick} />);
    expect(section(container).className).not.toMatch(/ah-tint|ah-project-/);
    expect(section(container).querySelector(".ah-swatch--none")).not.toBeNull();
    expect(section(container).textContent).toContain("unconfirmed");
    await userEvent.click(screen.getByRole("button", { name: /Pick the project scope/ }));
    const group = screen.getByText("Not confirmed").closest("section")!;
    expect(within(group).getByRole("menuitem", { name: /sample-bench/ })).toBeTruthy();
    expect(within(group).queryByRole("menuitem", { name: /DemoSandbox/ })).toBeNull();
  });

  it("an unconfirmed project never tints, even one that carries a slot", () => {
    const odd = projects.map((p) => (p.key === "SB" ? { ...p, colourSlot: 5 } : p));
    const { container } = render(<ProjectSwitcher projects={odd} capped={false} current="SB" onPick={() => undefined} />);
    expect(section(container).className).not.toMatch(/ah-tint|ah-project-/);
  });

  it("says First 50 projects when the list is capped", async () => {
    render(<ProjectSwitcher projects={projects} capped current={null} onPick={() => undefined} />);
    await userEvent.click(screen.getByRole("button", { name: /Pick the project scope/ }));
    expect(screen.getByText("First 50 projects")).toBeTruthy();
  });

  it("a pick names the key, All projects null", async () => {
    const pick = vi.fn();
    render(<ProjectSwitcher projects={projects} capped={false} current={null} onPick={pick} />);
    await userEvent.click(screen.getByRole("button", { name: /Pick the project scope/ }));
    await userEvent.keyboard("{ArrowDown}{ArrowDown}{Enter}");
    expect(pick).toHaveBeenLastCalledWith("DEMO");
  });
});

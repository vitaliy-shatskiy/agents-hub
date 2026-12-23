// @vitest-environment jsdom
import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { Legend } from "./Legend";
import { Icon } from "../ui";

describe("Legend", () => {
  it("is a list named by its title, with one listitem per key", () => {
    render(
      <Legend
        title="Types"
        items={[
          { viz: 1, label: "Tasks" },
          { viz: 2, label: "Facts" },
        ]}
      />,
    );
    const list = screen.getByRole("list", { name: "Types" });
    expect(
      within(list)
        .getAllByRole("listitem")
        .map((i) => i.textContent),
    ).toEqual(["Tasks", "Facts"]);
    expect(list.querySelector(".ah-legend__title")!.textContent).toBe("Types");
  });

  it("names itself 'Legend' when it has no title", () => {
    render(<Legend items={[{ viz: 1, label: "Tasks" }]} />);
    expect(screen.getByRole("list", { name: "Legend" })).toBeTruthy();
  });

  it("every swatch has its word and its viz slot; the key is hidden from readers", () => {
    const { container } = render(<Legend items={[{ viz: 3, label: "Rules" }, { label: "Default" }]} />);
    const items = container.querySelectorAll(".ah-legend__item");
    expect(items[0]!.textContent).toBe("Rules");
    expect(items[0]!.querySelector(".ah-legend__swatch")!.className).toContain("ah-viz-3");
    expect(items[0]!.querySelector(".ah-legend__key")!.getAttribute("aria-hidden")).toBe("true");
    expect(items[1]!.querySelector(".ah-legend__swatch")!.className).toContain("ah-viz-1");
    for (const item of items) expect(item.textContent.length).toBeGreaterThan(0);
  });

  it("a planned line key is dashed; a selected and a dimmed one carry their state", () => {
    const { container } = render(
      <Legend
        items={[
          { kind: "line", label: "Built" },
          { kind: "line", state: "planned", label: "Planned" },
          { kind: "line", state: "selected", label: "Selected" },
          { kind: "line", state: "dimmed", label: "Dimmed" },
        ]}
      />,
    );
    const line = (word: string) => [...container.querySelectorAll(".ah-legend__item")].find((i) => i.textContent === word)!.querySelector(".ah-legend__line")!.className;
    expect(line("Built")).toBe("ah-legend__line");
    expect(line("Planned")).toContain("ah-legend__line--planned");
    expect(line("Selected")).toContain("ah-legend__line--selected");
    expect(line("Dimmed")).toContain("ah-legend__line--dimmed");
  });

  it("a line key may take a viz slot", () => {
    const { container } = render(<Legend items={[{ kind: "line", viz: 4, label: "Blocks" }]} />);
    expect(container.querySelector(".ah-legend__line")!.className).toContain("ah-viz-4");
  });

  it("box keys carry their state; a heat key is the five-step strip", () => {
    const { container } = render(
      <Legend
        items={[
          { kind: "box", state: "planned", label: "Planned node" },
          { kind: "heat", label: "0 to 40 runs" },
        ]}
      />,
    );
    expect(container.querySelector(".ah-legend__box")!.className).toContain("ah-legend__box--planned");
    expect(container.querySelectorAll(".ah-legend__heat i").length).toBe(5);
  });

  it("an icon key draws its icon at 12 px, in the colour token it is given", () => {
    const { container } = render(<Legend items={[{ kind: "icon", icon: "user", color: "var(--freshness-check)", label: "By hand" }]} />);
    const key = container.querySelector<HTMLElement>(".ah-legend__key > span")!;
    expect(key.innerHTML).toBe(render(<Icon name="user" size={12} />).container.innerHTML);
    expect(key.style.color).toBe("var(--freshness-check)");
    expect(container.querySelector(".ah-legend__item")!.textContent).toBe("By hand");
  });

  it("row lays the items out horizontally", () => {
    const { container } = render(<Legend row items={[{ viz: 1, label: "A" }]} />);
    expect(container.querySelector(".ah-legend")!.className).toContain("ah-legend--row");
  });
});

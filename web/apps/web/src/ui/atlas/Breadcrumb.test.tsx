// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Breadcrumb } from "./Breadcrumb";

const path = (n: number) => Array.from({ length: n }, (_, i) => ({ id: `s${i + 1}`, label: `Segment ${i + 1}` }));

describe("Breadcrumb", () => {
  it("is a labelled nav with an ordered list, a chevron before every segment but the first", () => {
    const { container } = render(<Breadcrumb label="Path" items={path(3)} onSelect={() => undefined} />);
    const nav = screen.getByRole("navigation", { name: "Path" });
    expect(nav.querySelector("ol.ah-crumbs")).not.toBeNull();
    const li = [...nav.querySelectorAll("ol.ah-crumbs > li")];
    expect(li.map((l) => l.textContent)).toEqual(["Segment 1", "Segment 2", "Segment 3"]);
    expect(li.map((l) => l.querySelector(".ah-crumbs__sep svg.ah-icon") !== null)).toEqual([false, true, true]);
    expect(container.querySelectorAll(".ah-crumbs__sep")).toHaveLength(2);
  });

  it("the last segment is plain text with aria-current=page; every other one is a button", () => {
    const onSelect = vi.fn();
    const { container } = render(<Breadcrumb label="Path" items={path(3)} onSelect={onSelect} />);
    const items = [...container.querySelectorAll(".ah-crumbs__item")];
    expect(items.map((i) => i.tagName)).toEqual(["BUTTON", "BUTTON", "SPAN"]);
    expect(items.map((i) => i.getAttribute("aria-current"))).toEqual([null, null, "page"]);
    expect(container.querySelectorAll("[aria-current]")).toHaveLength(1);
    fireEvent.click(screen.getByRole("button", { name: "Segment 2" }));
    expect(onSelect).toHaveBeenCalledWith("s2");
    fireEvent.click(container.querySelector("[aria-current]")!);
    expect(onSelect).toHaveBeenCalledTimes(1);
  });

  it("an icon is drawn before the label, mono sets the label in mono", () => {
    const items = [
      { id: "a", label: "Hub", icon: "services" as const },
      { id: "b", label: "abc123", mono: true },
    ];
    const { container } = render(<Breadcrumb label="Path" items={items} onSelect={() => undefined} />);
    const [a, b] = [...container.querySelectorAll(".ah-crumbs__item")];
    expect(a!.querySelector("svg.ah-icon")).not.toBeNull();
    expect(a!.className).not.toContain("ah-mono");
    expect(b!.querySelector("svg")).toBeNull();
    expect(b!.className).toContain("ah-mono");
  });

  it("a path of five segments shows every segment", () => {
    render(<Breadcrumb label="Path" items={path(5)} onSelect={() => undefined} />);
    expect(screen.queryByRole("button", { name: "Show the hidden path segments" })).toBeNull();
    expect(screen.getAllByRole("listitem")).toHaveLength(5);
  });

  it("a 6-segment path collapses the middle into one ... segment: first, ..., the last three", () => {
    const { container } = render(<Breadcrumb label="Path" items={path(6)} onSelect={() => undefined} />);
    const li = screen.getAllByRole("listitem");
    expect(li.map((l) => l.textContent)).toEqual(["Segment 1", "...", "Segment 4", "Segment 5", "Segment 6"]);
    expect(container.querySelector("[aria-current]")!.textContent).toBe("Segment 6");
    expect(container.querySelectorAll(".ah-crumbs__sep")).toHaveLength(4);
  });

  it("the ... segment opens a menu of the hidden segments; a pick selects that segment", async () => {
    const onSelect = vi.fn();
    render(<Breadcrumb label="Path" items={path(7)} onSelect={onSelect} />);
    await userEvent.click(screen.getByRole("button", { name: "Show the hidden path segments" }));
    const menu = await screen.findByRole("menu");
    expect(
      within(menu)
        .getAllByRole("menuitem")
        .map((m) => m.textContent),
    ).toEqual(["Segment 2", "Segment 3", "Segment 4"]);
    await userEvent.keyboard("{ArrowDown}{Enter}");
    expect(onSelect).toHaveBeenCalledWith("s3");
  });
});

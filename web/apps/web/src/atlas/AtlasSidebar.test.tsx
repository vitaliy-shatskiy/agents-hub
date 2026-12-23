// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AtlasSidebar, type AtlasSidebarProps } from "./AtlasSidebar";

afterEach(cleanup);

const projects = [
  { key: "DEMO", name: "DemoSandbox", colourSlot: 1, work: false, confirmed: true },
  { key: "ORB", name: "Orbit API", colourSlot: 4, work: true, confirmed: true },
];

function sidebar(over: Partial<AtlasSidebarProps> = {}) {
  const onOpen = vi.fn();
  const onOpenAt = vi.fn();
  const props: AtlasSidebarProps = { home: null, view: null, filters: null, onOpen, onOpenAt, onToggle: vi.fn(), collapsed: false, onCollapse: vi.fn(), projects, ...over };
  const r = render(<AtlasSidebar {...props} />);
  return { ...r, onOpen, onOpenAt };
}
const row = (name: string) => screen.getByRole("treeitem", { name: new RegExp(`^${name}`) });

describe("AtlasSidebar: the views tree (frame AtlasFarCompact)", () => {
  it("the Project row lists the projects under it: the colour square, the Work marker", () => {
    sidebar();
    expect(row("Project").getAttribute("aria-expanded")).toBe("true");
    expect(row("DemoSandbox").querySelector(".ah-swatch.ah-project-1")).not.toBeNull();
    expect(row("Orbit API").querySelector(".ah-work")).not.toBeNull();
    expect(row("DemoSandbox").querySelector(".ah-work")).toBeNull();
  });

  it("with no project in scope the Project row opens the list, never the view with no project", () => {
    const s = sidebar();
    fireEvent.click(screen.getByRole("treeitem", { name: /^Project/ }).querySelector(".ah-tree__chevron")!);
    expect(screen.queryByRole("treeitem", { name: /^DemoSandbox/ })).toBeNull();
    fireEvent.click(row("Project"));
    expect(s.onOpen).not.toHaveBeenCalled();
    expect(s.onOpenAt).not.toHaveBeenCalled();
    expect(row("Project").getAttribute("aria-selected")).toBe("true");
    fireEvent.keyDown(screen.getByRole("tree"), { key: "ArrowDown" });
    expect(s.onOpenAt).toHaveBeenCalledWith("project", ["DEMO"]);
    fireEvent.click(row("Orbit API"));
    expect(s.onOpenAt).toHaveBeenCalledWith("project", ["ORB"]);
    expect(s.onOpen).not.toHaveBeenCalled();
  });

  it("with a project in scope the Project row opens that project", () => {
    const s = sidebar({ scope: "DEMO" });
    fireEvent.click(row("Project"));
    expect(s.onOpenAt).toHaveBeenCalledWith("project", ["DEMO"]);
    expect(s.onOpen).not.toHaveBeenCalled();
  });

  it("the open project's row is the selected one, its branch open", () => {
    sidebar({ view: "project", path: ["ORB", "container"] });
    expect(row("Orbit API").getAttribute("aria-selected")).toBe("true");
    expect(row("Project").getAttribute("aria-selected")).toBe("false");
  });

  it("Dynamic lists its scenarios once its set is read and opens one by its key", () => {
    const s = sidebar({ view: "dynamic", scenarios: [{ key: "cli-write", label: "A CLI write" }], path: [] });
    expect(row("A CLI write").getAttribute("aria-selected")).toBe("true");
    expect(row("Dynamic").getAttribute("aria-selected")).toBe("false");
    fireEvent.click(row("A CLI write"));
    expect(s.onOpenAt).toHaveBeenCalledWith("dynamic", ["cli-write"]);
  });

  it("Dynamic lists the home's scenarios before its set is read and opens one by its key", () => {
    const home = {
      cards: [],
      generation: null,
      readAt: "2026-11-16T00:00:00Z",
      scenarios: [
        { key: "r@scenario:write", label: "A CLI write" },
        { key: "r@scenario:read", label: "r@scenario:read" },
      ],
    };
    const s = sidebar({ home });
    fireEvent.click(row("Dynamic").querySelector(".ah-tree__chevron")!);
    expect(row("A CLI write")).toBeTruthy();
    expect(row("r@scenario:read")).toBeTruthy();
    fireEvent.click(row("A CLI write"));
    expect(s.onOpenAt).toHaveBeenCalledWith("dynamic", ["r@scenario:write"]);
  });

  it("a filter row is the kit's checkbox with the swatch before the icon; an edge kind is its word alone, not in mono", () => {
    const onToggle = vi.fn();
    const { container } = sidebar({
      view: "landscape",
      filters: { nodes: [{ type: "skill", count: 86, checked: true }], edges: [{ type: "runs", count: 199, checked: false }] },
      onToggle,
    });
    const node = container.querySelector("[data-filter='nodes'] .ah-atlas__row")!;
    expect(node.querySelector("label.ah-check > input.ah-check__el + .ah-check__box")).not.toBeNull();
    const face = [...node.querySelector(".ah-filter__face")!.children].map((e) => String(e.getAttribute("class")).split(" ")[0]);
    expect(face).toEqual(["ah-swatch", "ah-icon", "ah-atlas__row-word"]);
    expect(node.querySelector(".ah-atlas__row-count")!.textContent).toBe("86");
    const edge = container.querySelector("[data-filter='edges'] .ah-atlas__row")!;
    expect(edge.querySelector(".ah-swatch, .ah-icon:not(.ah-check__box .ah-icon)")).toBeNull();
    expect(edge.querySelector(".ah-atlas__row-word")!.classList.contains("ah-mono")).toBe(false);
    fireEvent.click(edge.querySelector("input")!);
    expect(onToggle).toHaveBeenCalledWith("hideEdges", "runs", true);
    expect(screen.getByRole("group", { name: "Edge kinds" })).toBeTruthy();
  });
});

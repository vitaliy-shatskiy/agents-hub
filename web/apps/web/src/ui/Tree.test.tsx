// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/react";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { Tree, type TreeNode } from "./Tree";

describe("Tree", () => {
  const nodes: TreeNode[] = [
    { id: "all", label: "All projects", icon: "agents", count: 12 },
    {
      id: "org",
      label: "Personal",
      children: [
        { id: "dm", label: "Demo Project", color: 2, count: 7 },
        { id: "ag", label: "Agents Hub", color: null, work: true, count: 5 },
      ],
    },
  ];

  function Host({ onOpen, start = "all" }: { onOpen?: (n: TreeNode) => void; start?: string | null }) {
    const [sel, setSel] = useState<string | null>(start);
    const [open, setOpen] = useState(new Set<string>());
    return <Tree label="Projects" nodes={nodes} selectedId={sel} onSelect={setSel} expanded={open} onExpand={(id, o) => setOpen((s) => new Set(o ? [...s, id] : [...s].filter((x) => x !== id)))} onOpen={onOpen} />;
  }
  const row = (id: string) => document.querySelector<HTMLElement>(`[data-node="${id}"]`)!;

  it("prints counts, the colour square of a project and the Work marker", () => {
    render(<Host />);
    fireEvent.keyDown(row("all"), { key: "ArrowDown" });
    fireEvent.keyDown(row("org"), { key: "ArrowRight" });
    expect(row("dm").querySelector(".ah-swatch.ah-project-2")).not.toBeNull();
    expect(row("dm").querySelector(".ah-tree__end")!.textContent).toBe("7");
    expect(row("ag").querySelector(".ah-work")).not.toBeNull();
    expect(row("ag").querySelector(".ah-swatch")!.className).not.toMatch(/ah-project-\d/);
    expect(row("all").querySelector(".ah-tree__end")!.textContent).toBe("12");
  });

  it("prints meta right after the label, before the end", () => {
    render(<Tree label="Views" nodes={[{ id: "r", label: "Ready", meta: "4", end: <span>x</span> }]} selectedId={null} onSelect={() => undefined} expanded={new Set()} onExpand={() => undefined} />);
    expect([...row("r").children].map((c) => c.className).slice(-3)).toEqual(["ah-tree__label", "ah-tree__meta", "ah-tree__end"]);
    expect(row("r").querySelector(".ah-tree__meta")!.textContent).toBe("4");
  });

  it("one tab stop (the selected row); arrows move the selection and Right / Left expand and collapse", () => {
    render(<Host />);
    expect([...document.querySelectorAll<HTMLElement>("[role=treeitem]")].filter((r) => r.tabIndex === 0).map((r) => r.dataset.node)).toEqual(["all"]);
    fireEvent.keyDown(row("all"), { key: "ArrowDown" });
    expect(row("org").getAttribute("aria-selected")).toBe("true");
    fireEvent.keyDown(row("org"), { key: "ArrowRight" });
    expect(row("org").getAttribute("aria-expanded")).toBe("true");
    fireEvent.keyDown(row("org"), { key: "ArrowRight" });
    expect(row("dm").getAttribute("aria-selected")).toBe("true");
    expect(row("dm").getAttribute("aria-level")).toBe("2");
    fireEvent.keyDown(row("dm"), { key: "ArrowLeft" });
    expect(row("org").getAttribute("aria-selected")).toBe("true");
    fireEvent.keyDown(row("org"), { key: "ArrowLeft" });
    expect(row("org").getAttribute("aria-expanded")).toBe("false");
  });

  it("Enter toggles a branch and opens a leaf", () => {
    const onOpen = vi.fn();
    render(<Host onOpen={onOpen} start="org" />);
    fireEvent.keyDown(row("org"), { key: "Enter" });
    expect(row("org").getAttribute("aria-expanded")).toBe("true");
    fireEvent.keyDown(row("org"), { key: "ArrowRight" });
    fireEvent.keyDown(row("dm"), { key: "Enter" });
    expect(onOpen).toHaveBeenCalledWith(expect.objectContaining({ id: "dm" }));
  });

  it("the first click selects, a click on the selected row acts; the chevron toggles at any time", () => {
    render(<Host start={null} />);
    fireEvent.click(row("org"));
    expect(row("org").getAttribute("aria-selected")).toBe("true");
    expect(row("org").getAttribute("aria-expanded")).toBe("false");
    fireEvent.click(row("org"));
    expect(row("org").getAttribute("aria-expanded")).toBe("true");
    fireEvent.click(row("org").querySelector(".ah-tree__chevron")!);
    expect(row("org").getAttribute("aria-expanded")).toBe("false");
  });

  it("hover never selects", () => {
    render(<Host start="all" />);
    fireEvent.pointerEnter(row("org"));
    fireEvent.mouseOver(row("org"));
    expect(row("all").getAttribute("aria-selected")).toBe("true");
    expect(row("org").getAttribute("aria-selected")).toBe("false");
  });
});

// jsdom lays nothing out: the rule is pinned by its text.
describe("Tree's selected row", () => {
  it("shows its state beyond colour by a bold name, with no accent bar at its leading edge", () => {
    const css = readFileSync(join(import.meta.dirname, "layout.css"), "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
    const rule = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].find((m) => m[1]!.trim() === '.ah-tree__row[aria-selected="true"]')?.[2] ?? "";
    expect(rule).toMatch(/font-weight:\s*600/);
    expect(rule).not.toMatch(/box-shadow|border-left|border-inline-start/);
  });
});

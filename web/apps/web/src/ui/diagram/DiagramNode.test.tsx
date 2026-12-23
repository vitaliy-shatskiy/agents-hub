// @vitest-environment jsdom
import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { DiagramNode, type DiagramNodeProps } from "./DiagramNode";

const props: DiagramNodeProps = { id: "n", box: { x: 0, y: 0, w: 200, h: 44 }, kind: "node", current: false, selected: false, onClick: () => undefined, title: "D2", subtitle: "Decisions", icon: "history", family: 1, tooltip: "D2" };

describe("DiagramNode", () => {
  it("struck draws the title struck through (.ah-node--struck); without it the class is absent", () => {
    const { container, rerender } = render(<DiagramNode {...props} struck />);
    expect(container.querySelector(".ah-node")!.classList.contains("ah-node--struck")).toBe(true);
    rerender(<DiagramNode {...props} />);
    expect(container.querySelector(".ah-node")!.classList.contains("ah-node--struck")).toBe(false);
  });

  it("marks are read after the name", () => {
    const { container } = render(<DiagramNode {...props} marks={["superseded by D5", "cited by nothing"]} />);
    expect(container.querySelector(".ah-node")!.getAttribute("aria-label")).toBe("D2, Decisions, superseded by D5, cited by nothing");
  });
});

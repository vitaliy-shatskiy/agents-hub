// @vitest-environment jsdom
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { ViewCard } from "./ViewCard";

type Props = Parameters<typeof ViewCard>[0];

const base = (): Props => ({
  id: "landscape",
  title: "Landscape",
  icon: "services",
  question: "What does the hub talk to?",
  counts: "43 nodes, 96 edges",
  generated: "09.10.2026 14:05",
  selected: false,
  active: false,
  onSelect: vi.fn(),
  onOpen: vi.fn(),
});

describe("ViewCard", () => {
  it("prints the title, the question, the counts and the generation date in the README's markup", () => {
    const { container } = render(<ViewCard {...base()} kbd={["G", "L"]} />);
    const card = container.querySelector("article.ah-vcard") as HTMLElement;
    expect(card.getAttribute("data-view")).toBe("landscape");
    expect(card.querySelector("button.ah-vcard__title > svg.ah-icon + span")!.textContent).toBe("Landscape");
    expect(card.querySelector("p.ah-vcard__q")!.textContent).toBe("What does the hub talk to?");
    expect(card.querySelector(".ah-vcard__meta > span.ah-mono")!.textContent).toBe("43 nodes, 96 edges");
    expect(card.querySelector(".ah-vcard__gen")!.textContent).toBe("generated 09.10.2026 14:05");
    expect(card.querySelector(".ah-vcard__gen .ah-mono")!.textContent).toBe("09.10.2026 14:05");
    expect(container.querySelector(".ah-vcard__extra")).toBeNull();
  });

  it("kbd shows the two-key jump in the top right corner, one cap per key", () => {
    const { container } = render(<ViewCard {...base()} kbd={["G", "L"]} />);
    expect([...container.querySelectorAll(".ah-vcard__kbd kbd")].map((k) => k.textContent)).toEqual(["G", "L"]);
    expect(render(<ViewCard {...base()} />).container.querySelector(".ah-vcard__kbd")).toBeNull();
  });

  it("hover never selects; the first click selects; a click on the selected card opens", () => {
    const props = base();
    const { rerender } = render(<ViewCard {...props} />);
    const title = screen.getByRole("button", { name: "Landscape" });
    fireEvent.pointerEnter(title);
    fireEvent.mouseOver(title);
    expect(props.onSelect).not.toHaveBeenCalled();
    expect(props.onOpen).not.toHaveBeenCalled();
    fireEvent.click(title);
    expect(props.onSelect).toHaveBeenCalledTimes(1);
    expect(props.onOpen).not.toHaveBeenCalled();
    rerender(<ViewCard {...props} selected active />);
    fireEvent.click(title);
    expect(props.onOpen).toHaveBeenCalledTimes(1);
    expect(props.onSelect).toHaveBeenCalledTimes(1);
  });

  it("Enter opens the view, and only once (it does not also click)", () => {
    const props = base();
    render(<ViewCard {...props} />);
    const title = screen.getByRole("button", { name: "Landscape" });
    expect(fireEvent.keyDown(title, { key: "Enter" })).toBe(false); // Default prevented, so no synthetic click follows.
    expect(props.onOpen).toHaveBeenCalledTimes(1);
    expect(props.onSelect).not.toHaveBeenCalled();
  });

  it("the question keeps two lines: the whole text in a clamped paragraph whose box is always two lines high", () => {
    const long = "A question that runs on for much longer than two lines of a 288px card, so the box has to cut it, not the markup. ".repeat(3).trim();
    const { container } = render(<ViewCard {...base()} question={long} />);
    expect(container.querySelector(".ah-vcard__q")!.textContent).toBe(long);
    expect(render(<ViewCard {...base()} question="Short." />).container.querySelector("p.ah-vcard__q")).not.toBeNull();
    const css = readFileSync(resolve(import.meta.dirname, "../../design/bundle.css"), "utf8");
    const rule = /\.ah-vcard__q \{([^}]*)\}/.exec(css)![1]!;
    expect(rule).toContain("min-height: 32px");
    expect(rule).toContain("-webkit-line-clamp: 2");
  });

  it("stale shows the Freshness check chip after the counts, the reason as its tooltip", () => {
    const { container } = render(<ViewCard {...base()} stale="decisions.md changed after this view was generated" />);
    const meta = container.querySelector(".ah-vcard__meta")!;
    expect([...meta.children].map((c) => c.className.split(" ")[0])).toEqual(["ah-mono", "ah-chip", "ah-vcard__gen"]);
    const chip = meta.querySelector(".ah-chip--fresh-check") as HTMLElement;
    expect(chip.textContent).toBe("check");
    expect(chip.getAttribute("title")).toBe("decisions.md changed after this view was generated");
    // The title's button covers the chip, so the pointer reaches the reason on the button.
    expect(screen.getByRole("button", { name: "Landscape" }).getAttribute("title")).toBe("decisions.md changed after this view was generated");
    const plain = render(<ViewCard {...base()} />).container;
    expect(plain.querySelector(".ah-chip")).toBeNull();
    expect(plain.querySelector("button")!.hasAttribute("title")).toBe(false);
  });

  it("selected marks aria-current; active adds the selection class; active=false keeps the inactive look", () => {
    const { container, rerender } = render(<ViewCard {...base()} selected active />);
    const card = () => container.querySelector("article")!;
    expect(card().getAttribute("aria-current")).toBe("true");
    expect(card().className).toContain("ah-vcard--selected");
    expect(card().className).toContain("ah-vcard--active");
    rerender(<ViewCard {...base()} selected active={false} />);
    expect(card().className).toContain("ah-vcard--selected");
    expect(card().className).not.toContain("ah-vcard--active");
    rerender(<ViewCard {...base()} active />);
    expect(card().className).not.toContain("ah-vcard--selected");
    expect(card().className).not.toContain("ah-vcard--active");
    expect(card().hasAttribute("aria-current")).toBe(false);
  });

  it("children are the extra line; a view that is not generated prints no date", () => {
    const { container } = render(
      <ViewCard {...base()} generated={null}>
        <span>AG</span>
      </ViewCard>,
    );
    expect(container.querySelector(".ah-vcard__extra")!.textContent).toBe("AG");
    expect(container.querySelector(".ah-vcard__gen")).toBeNull();
  });

  it("the whole card is one control: the title is its only button", () => {
    const { container } = render(<ViewCard {...base()} stale="x" />);
    expect(container.querySelectorAll("button")).toHaveLength(1);
  });
});

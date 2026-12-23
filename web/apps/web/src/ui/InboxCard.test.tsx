// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { InboxCard, type InboxCardProps } from "./InboxCard";

describe("InboxCard", () => {
  const base = (): InboxCardProps => ({
    code: "DEMO-142",
    color: 3,
    work: false,
    priority: "P1",
    since: "06.10.2026 08:15",
    title: "Pick the storage engine",
    question: "SQLite or Postgres?",
    askedBy: "worker-7",
    askedKind: "agent",
    session: "a1b2",
    selected: false,
    active: false,
    onSelect: vi.fn(),
    onOpen: vi.fn(),
    onAnswer: vi.fn(),
  });

  it("prints project, priority, date, title, the whole question, who asked and the session", () => {
    const { container } = render(<InboxCard {...base()} work />);
    expect(container.querySelector(".ah-swatch.ah-project-3")).not.toBeNull();
    expect(container.querySelector(".ah-project__code")!.textContent).toBe("DEMO-142");
    expect(container.querySelector(".ah-work")).not.toBeNull();
    expect(container.querySelector(".ah-priority")!.textContent).toBe("P1");
    expect(container.querySelector(".ah-inbox__since")!.textContent).toBe("06.10.2026 08:15");
    expect(container.querySelector(".ah-inbox__question")!.textContent).toBe("SQLite or Postgres?");
    expect(container.querySelector(".ah-inbox__by")!.textContent).toBe("worker-7");
    expect(container.querySelector(".ah-session")!.textContent).toBe("a1b2");
  });

  it("a long session is the copyable session chip: short form, whole id on hover, a click copies it", () => {
    const full = "site:355a1b2c9d8e4f00";
    const writeText = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
    render(<InboxCard {...base()} session="site · 355a1b2c" sessionFull={full} />);
    const chip = screen.getByRole("button", { name: `Session ${full}, waiting. Click to copy the id` });
    expect(chip.textContent).toBe("site · 355a1b2c");
    fireEvent.click(chip);
    expect(writeText).toHaveBeenCalledWith(full);
  });

  it("the title sits in the kit's two-line clamp and the question in its three-line one; no title attribute (the tooltip layer shows a cut text whole)", () => {
    const long = "Pick the storage engine for the hub. ".repeat(20);
    const { container } = render(<InboxCard {...base()} title={long} question={long} />);
    const q = container.querySelector("p.ah-inbox__question")!;
    expect(q.textContent).toBe(long);
    expect(q.hasAttribute("title")).toBe(false);
    const tl = container.querySelector(".ah-inbox__title > span.ah-inbox__tl")!;
    expect(tl.textContent).toBe(long);
    expect(container.querySelector(".ah-inbox__title")!.hasAttribute("title")).toBe(false);
  });

  it("no question and no session print neither line", () => {
    const { container } = render(<InboxCard {...base()} question={null} session={null} />);
    expect(container.querySelector(".ah-inbox__question")).toBeNull();
    expect(container.querySelector(".ah-session")).toBeNull();
  });

  it("hover does not select; the first click selects; a click on the selected card opens", () => {
    const props = base();
    const { rerender } = render(<InboxCard {...props} />);
    const title = screen.getByRole("button", { name: "Pick the storage engine" });
    fireEvent.pointerEnter(title);
    fireEvent.mouseOver(title);
    expect(props.onSelect).not.toHaveBeenCalled();
    fireEvent.click(title);
    expect(props.onSelect).toHaveBeenCalledTimes(1);
    expect(props.onOpen).not.toHaveBeenCalled();
    rerender(<InboxCard {...props} selected active />);
    fireEvent.click(title);
    expect(props.onOpen).toHaveBeenCalledTimes(1);
  });

  it("Answer is a small default button (not primary) and answers without selecting", () => {
    const props = base();
    render(<InboxCard {...props} />);
    const answer = screen.getByRole("button", { name: "Answer" });
    expect(answer.className).toContain("ah-btn--sm");
    expect(answer.className).not.toContain("ah-btn--primary");
    fireEvent.click(answer);
    expect(props.onAnswer).toHaveBeenCalledTimes(1);
    expect(props.onSelect).not.toHaveBeenCalled();
  });

  it("the title is the card's button: the whole card is one select/open control", () => {
    const { container } = render(<InboxCard {...base()} />);
    expect(container.querySelectorAll(".ah-inbox__head button")).toHaveLength(1);
  });

  it("selected marks aria-current; active adds the selection class", () => {
    const { container, rerender } = render(<InboxCard {...base()} selected />);
    expect(container.querySelector(".ah-inbox--selected")!.getAttribute("aria-current")).toBe("true");
    expect(container.querySelector(".ah-inbox--active")).toBeNull();
    rerender(<InboxCard {...base()} selected active />);
    expect(container.querySelector(".ah-inbox--active")).not.toBeNull();
  });
});

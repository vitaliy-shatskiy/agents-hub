// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { DiffHunk } from "./DiffHunk";

const props = { range: "lines 10-13", added: 2, removed: 1, terms: ["sdk-pin", "10.0.1"], open: false, onToggle: () => undefined, code: "one\ntwo\nthree", marks: { 2: "removed", 3: "added" } as const };
const view = (over: Partial<Parameters<typeof DiffHunk>[0]> = {}) => render(<DiffHunk {...props} {...over} />);

describe("DiffHunk", () => {
  it("the head is one button with the range in mono", () => {
    const { container } = view();
    const head = container.querySelector("button.ah-hunk__head") as HTMLElement;
    expect(container.querySelectorAll("button")).toHaveLength(1);
    expect(head.querySelector(".ah-hunk__range")!.textContent).toBe("lines 10-13");
    expect(head.querySelector(".ah-hunk__range")!.className).toContain("ah-mono");
  });

  it("+N and -N each carry a screen-reader word", () => {
    const { container } = view();
    expect(container.querySelector(".ah-hunk__add")!.textContent).toBe("+2");
    expect(container.querySelector(".ah-hunk__add")!.getAttribute("aria-label")).toBe("2 added");
    expect(container.querySelector(".ah-hunk__del")!.textContent).toBe("-1");
    expect(container.querySelector(".ah-hunk__del")!.getAttribute("aria-label")).toBe("1 removed");
  });

  it("the terms are mono tags, or the none text (default and given)", () => {
    const { container } = view();
    expect([...container.querySelectorAll(".ah-hunk__term")].map((n) => n.textContent)).toEqual(["sdk-pin", "10.0.1"]);
    expect(container.querySelector(".ah-hunk__none")).toBeNull();
    const none = view({ terms: [] }).container;
    expect(none.querySelector(".ah-hunk__none")!.textContent).toBe("no term of the fact");
    expect(none.querySelector(".ah-hunk__term")).toBeNull();
    expect(view({ terms: [], none: "nothing" }).container.querySelectorAll(".ah-hunk__none")[0]!.textContent).toBe("nothing");
  });

  it("aria-expanded follows open", () => {
    expect(view().getByRole("button").getAttribute("aria-expanded")).toBe("false");
  });

  it("Enter and Space call onToggle, a click too", async () => {
    const onToggle = vi.fn();
    view({ onToggle });
    const head = screen.getByRole("button");
    head.focus();
    await userEvent.keyboard("{Enter}");
    await userEvent.keyboard(" ");
    await userEvent.click(head);
    expect(onToggle).toHaveBeenCalledTimes(3);
  });

  it("open shows a CodeBlock without line numbers or header, carrying the marks", () => {
    const { container } = view({ open: true });
    expect(screen.getByRole("button").getAttribute("aria-expanded")).toBe("true");
    const code = container.querySelector(".ah-hunk__code") as HTMLElement;
    expect(code.className).toContain("ah-code");
    expect(code.querySelector(".ah-code__ln")).toBeNull();
    expect(code.querySelector(".ah-code__header")).toBeNull();
    expect([...code.querySelectorAll(".ah-code__mark")].map((m) => m.textContent)).toEqual([" ", "-", "+"]);
    expect(container.querySelector(".ah-hunk")!.className).toContain("ah-hunk--open");
  });

  it("folded shows no lines", () => {
    expect(view().container.querySelector(".ah-code")).toBeNull();
  });

  it("ah-hunk--match when it has terms, not without", () => {
    expect(view().container.querySelector(".ah-hunk")!.className).toContain("ah-hunk--match");
    expect(view({ terms: [] }).container.querySelector(".ah-hunk")!.className).not.toContain("ah-hunk--match");
  });
});

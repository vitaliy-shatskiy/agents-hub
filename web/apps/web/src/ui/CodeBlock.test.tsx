// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { CodeBlock } from "./CodeBlock";

const lines = (c: HTMLElement) => [...c.querySelectorAll<HTMLElement>(".ah-code__line")];

describe("CodeBlock", () => {
  it("numbers the lines from startLine", () => {
    const { container } = render(<CodeBlock code={"a\nb\nc"} startLine={10} />);
    expect([...container.querySelectorAll(".ah-code__ln")].map((n) => n.textContent)).toEqual(["10", "11", "12"]);
    expect((container.querySelector(".ah-code__lines") as HTMLElement).style.getPropertyValue("--ah-ln")).toBe("2");
  });

  it("lineNumbers={false} drops the numbers and the block is plain", () => {
    const { container } = render(<CodeBlock code={"a\nb"} lineNumbers={false} copy={false} />);
    expect(container.querySelector(".ah-code__ln")).toBeNull();
    expect(container.querySelector(".ah-code")!.className).toContain("ah-code--plain");
    expect(container.querySelector(".ah-code__header")).toBeNull();
  });

  it("a highlighted line has ah-code__line--hl", () => {
    const { container } = render(<CodeBlock code={"a\nb\nc"} highlight={[2]} />);
    expect(lines(container).map((l) => l.className.includes("ah-code__line--hl"))).toEqual([false, true, false]);
  });

  it("onLineClick reports the line number, and Up and Down move the pick", async () => {
    const onLineClick = vi.fn();
    const { container, rerender } = render(<CodeBlock code={"a\nb\nc"} startLine={5} highlight={[6]} onLineClick={onLineClick} />);
    await userEvent.click(lines(container)[2]!);
    expect(onLineClick).toHaveBeenLastCalledWith(7);
    const scroll = container.querySelector(".ah-code__scroll") as HTMLElement;
    scroll.focus();
    await userEvent.keyboard("{ArrowDown}");
    expect(onLineClick).toHaveBeenLastCalledWith(7);
    await userEvent.keyboard("{ArrowUp}");
    expect(onLineClick).toHaveBeenLastCalledWith(5);
    rerender(<CodeBlock code={"a\nb\nc"} startLine={5} highlight={[7]} onLineClick={onLineClick} />);
    await userEvent.keyboard("{ArrowDown}");
    expect(onLineClick).toHaveBeenLastCalledWith(7);
  });

  it("Up and Down do nothing without onLineClick, and a chord with a modifier is left alone", () => {
    const onLineClick = vi.fn();
    const { container } = render(<CodeBlock code={"a\nb"} highlight={[1]} onLineClick={onLineClick} />);
    const scroll = container.querySelector(".ah-code__scroll") as HTMLElement;
    scroll.focus();
    const chord = new KeyboardEvent("keydown", { key: "ArrowDown", altKey: true, bubbles: true, cancelable: true });
    scroll.dispatchEvent(chord);
    expect(chord.defaultPrevented).toBe(false);
    expect(onLineClick).not.toHaveBeenCalled();
    const plain = render(<CodeBlock code={"a\nb"} />).container;
    const ev = new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true, cancelable: true });
    (plain.querySelector(".ah-code__scroll") as HTMLElement).dispatchEvent(ev);
    expect(ev.defaultPrevented).toBe(false);
  });

  it("a diff line carries its + - or ~ mark and class", () => {
    const { container } = render(<CodeBlock code={"a\nb\nc\nd"} diff={{ 1: "added", 2: "removed", 3: "changed" }} />);
    expect([...container.querySelectorAll(".ah-code__mark")].map((m) => m.textContent)).toEqual(["+", "-", "~", " "]);
    expect(lines(container).map((l) => /ah-code__line--(added|removed|changed)/.exec(l.className)?.[1] ?? null)).toEqual(["added", "removed", "changed", null]);
  });

  it("the copy button announces Copied and puts the code on the clipboard", async () => {
    const user = userEvent.setup();
    render(<CodeBlock code={"x = 1\ny = 2"} title="a.txt" />);
    expect(screen.queryByRole("status")?.textContent ?? "").toBe("");
    await user.click(screen.getByRole("button", { name: "Copy code" }));
    expect(await screen.findByRole("status")).toHaveProperty("textContent", "Copied");
    expect(await navigator.clipboard.readText()).toBe("x = 1\ny = 2");
    expect(screen.getByRole("button", { name: "Copied" })).toBeTruthy();
  });

  it("a failing clipboard does not announce Copied", async () => {
    const user = userEvent.setup();
    render(<CodeBlock code="x" />);
    vi.spyOn(navigator.clipboard, "writeText").mockRejectedValueOnce(new Error("blocked"));
    await user.click(screen.getByRole("button", { name: "Copy code" }));
    await Promise.resolve();
    expect(screen.queryByText("Copied")).toBeNull();
  });

  it("text is never altered: a trailing space, a tab and an empty line render as they are", () => {
    const code = "a \t\n\n\tb  ";
    const { container } = render(<CodeBlock code={code} lang="text" copy={false} />);
    expect(lines(container).map((l) => l.querySelector(".ah-code__text")!.textContent)).toEqual(["a \t", "", "\tb  "]);
  });

  it("json colours keys, strings, numbers and keywords without changing a character", () => {
    const code = '{"a": [1, "x", true, null]}';
    const { container } = render(<CodeBlock code={code} lang="json" copy={false} />);
    expect(container.querySelector(".ah-tok-property")!.textContent).toBe('"a"');
    expect(container.querySelector(".ah-tok-number")!.textContent).toBe("1");
    expect(container.querySelector(".ah-tok-string")!.textContent).toBe('"x"');
    expect([...container.querySelectorAll(".ah-tok-keyword")].map((n) => n.textContent)).toEqual(["true", "null"]);
    expect(container.querySelector(".ah-code__text")!.textContent).toBe(code);
  });

  it("wrap and maxHeight reach the markup; maxHeight={false} sets none", () => {
    const { container } = render(<CodeBlock code="a" wrap maxHeight={120} copy={false} />);
    expect(container.querySelector(".ah-code")!.className).toContain("ah-code--wrap");
    expect((container.querySelector(".ah-code__scroll") as HTMLElement).style.maxHeight).toBe("120px");
    const off = render(<CodeBlock code="a" maxHeight={false} copy={false} />).container;
    expect((off.querySelector(".ah-code__scroll") as HTMLElement).style.maxHeight).toBe("");
  });

  it("the block is a named group; the scroll area can be focused", () => {
    const { container } = render(<CodeBlock code="a" title="a.txt" />);
    expect(screen.getByRole("group", { name: "Code: a.txt" })).toBeTruthy();
    expect(container.querySelector(".ah-code__scroll")!.getAttribute("tabindex")).toBe("0");
    expect(container.querySelector(".ah-code__title")!.textContent).toBe("a.txt");
  });
});

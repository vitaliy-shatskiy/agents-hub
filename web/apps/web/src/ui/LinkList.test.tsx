// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { LinkList, type LinkRow } from "./LinkList";

const row = (id: number, type: string, over: Partial<LinkRow> = {}): LinkRow => ({
  id,
  type,
  outgoing: true,
  readiness: false,
  code: `DEMO-${id}`,
  title: `Task ${id}`,
  status: "open",
  color: 2,
  work: false,
  ...over,
});

describe("LinkList", () => {
  it("lists the four readiness types first, in their order, and marks them", () => {
    const links = [row(1, "relates"), row(2, "conditional-blocks", { readiness: true }), row(3, "waits-for", { readiness: true }), row(4, "blocks", { readiness: true }), row(5, "parent-child", { readiness: true }), row(6, "caused-by")];
    const { container } = render(<LinkList links={links} total={6} onOpen={() => undefined} />);
    const groups = [...container.querySelectorAll(".ah-links__group")];
    expect(groups.map((g) => g.querySelector(".ah-rule-title .ah-mono")!.textContent)).toEqual(["blocks", "parent-child", "waits-for", "conditional-blocks", "caused-by", "relates"]);
    expect(groups.map((g) => g.querySelector(".ah-rule-title")!.textContent.includes("readiness"))).toEqual([true, true, true, true, false, false]);
  });

  it("prints statusNote after the status", () => {
    const { container } = render(<LinkList links={[row(1, "blocks", { status: "open", statusNote: "done now", readiness: true })]} total={1} onOpen={() => undefined} />);
    const parts = [...container.querySelector(".ah-links__row")!.children].map((c) => c.textContent);
    expect(parts.slice(-2)).toEqual(["open", "done now"]);
  });

  it("one click opens the other task by code", async () => {
    const onOpen = vi.fn();
    render(<LinkList links={[row(7, "blocks")]} total={1} onOpen={onOpen} />);
    await userEvent.click(screen.getByRole("button", { name: /DEMO-7/ }));
    expect(onOpen).toHaveBeenCalledExactlyOnceWith("DEMO-7");
  });

  it("removes through its own button; read-only has none", async () => {
    const onRemove = vi.fn();
    const links = [row(7, "blocks")];
    const { rerender } = render(<LinkList links={links} total={1} onOpen={() => undefined} onRemove={onRemove} />);
    await userEvent.click(screen.getByRole("button", { name: "Remove link to DEMO-7" }));
    expect(onRemove).toHaveBeenCalledExactlyOnceWith(7);
    // The row beside the remove button shrinks, so a long title cuts and the status stays in view.
    expect(document.querySelector<HTMLElement>(".ah-links__row")!.style.minWidth).toBe("0px");
    rerender(<LinkList links={links} total={1} onOpen={() => undefined} onRemove={onRemove} readOnly />);
    expect(screen.queryByRole("button", { name: /Remove/ })).toBeNull();
  });

  it("says the cap when only a part is loaded, and 'No links' when empty", () => {
    const { rerender, container } = render(<LinkList links={[row(1, "relates")]} total={130} onOpen={() => undefined} />);
    expect(screen.getByText("1 of 130 links")).toBeTruthy();
    rerender(<LinkList links={[]} total={0} onOpen={() => undefined} />);
    expect(container.textContent).toBe("No links");
  });
});

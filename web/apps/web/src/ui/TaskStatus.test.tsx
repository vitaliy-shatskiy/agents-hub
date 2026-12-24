// @vitest-environment jsdom
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { statusOrder, type DisplayStatus } from "@agentshub/core/tasks/vocab";
import { Priority, TaskStatus } from "./TaskStatus";

const words: Record<DisplayStatus, string> = {
  open: "open",
  in_progress: "in progress",
  blocked: "blocked",
  waiting: "waiting for owner",
  deferred: "deferred",
  watch: "watch",
  done: "done",
  dropped: "dropped",
};

describe("TaskStatus", () => {
  it.each(statusOrder.filter((s) => s !== "deferred"))("%s: an icon and its word", (status) => {
    const { container } = render(<TaskStatus status={status} />);
    const chip = container.querySelector(".ah-chip") as HTMLElement;
    expect(chip.className).toContain(`ah-chip--task-${status.replace("_", "-")}`);
    expect(chip.textContent).toBe(words[status]);
    expect(chip.querySelector("svg.ah-icon")).toBeTruthy();
  });

  it("deferred prints its date, whatever shape the date arrives in", () => {
    for (const until of ["2026-10-12", "12.10.2026", "2026-10-12T09:30:00"]) {
      const { container, unmount } = render(<TaskStatus status="deferred" deferUntil={until} />);
      expect(container.textContent).toBe("deferred to 12.10.2026");
      expect(container.querySelector("svg")).toBeTruthy();
      unmount();
    }
  });

  it("compact shortens the word and moves the full wording to the tooltip", () => {
    const year = new Date().getFullYear();
    const { container, rerender } = render(<TaskStatus status="waiting" compact />);
    expect(container.textContent).toBe("waiting");
    expect(container.querySelector(".ah-chip")!.getAttribute("title")).toBe("waiting for owner");
    rerender(<TaskStatus status="deferred" deferUntil={`${year}-10-12`} compact />);
    expect(container.textContent).toBe("deferred 12.10");
    expect(container.querySelector(".ah-chip")!.getAttribute("title")).toBe(`deferred to 12.10.${year}`);
    rerender(<TaskStatus status="deferred" deferUntil="2031-01-15" compact />);
    expect(container.textContent).toBe("deferred 15.01.31");
  });

  it("label replaces the word and keeps the status colour and icon", () => {
    const { container } = render(<TaskStatus status="waiting" label="Waiting for you" compact />);
    expect(container.textContent).toBe("Waiting for you");
    expect(container.querySelector(".ah-chip")!.className).toContain("ah-chip--task-waiting");
    expect(container.querySelector("svg")).toBeTruthy();
    expect(container.querySelector(".ah-chip")!.getAttribute("title")).toBeNull();
  });

  it("blocked carries its reason as the tooltip, and is never a button even with onChange", () => {
    const { container } = render(<TaskStatus status="blocked" blockedReason={["blocked by DEMO-139 (open)"]} onChange={() => undefined} />);
    expect(container.querySelector(".ah-chip")!.getAttribute("title")).toBe("blocked by DEMO-139 (open)");
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("with onChange the chip opens a menu of the seven settable statuses, never blocked; a pick changes and closes", async () => {
    const onChange = vi.fn();
    render(<TaskStatus status="open" onChange={onChange} />);
    const button = screen.getByRole("button", { name: "Status: open, change" });
    await userEvent.click(button);
    const menu = await screen.findByRole("menu", { name: "Status: open, change" });
    const items = within(menu).getAllByRole("menuitemradio");
    expect(items.map((i) => i.textContent)).toEqual(["open", "in progress", "waiting for owner", "deferred", "watch", "done", "dropped"]);
    expect(items.some((i) => /blocked/.test(i.textContent ?? ""))).toBe(false);
    expect(within(menu).getByRole("menuitemradio", { name: "open" }).getAttribute("aria-checked")).toBe("true");
    // A picker picks on one click: opening it was the explicit first step.
    await userEvent.click(within(menu).getByRole("menuitemradio", { name: "done" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onChange).toHaveBeenCalledWith("done");
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("a press that starts on the chip and is released over a row picks nothing (a drift is no pick)", async () => {
    const onChange = vi.fn();
    const user = userEvent.setup();
    render(<TaskStatus status="open" onChange={onChange} />);
    await user.pointer({ keys: "[MouseLeft>]", target: screen.getByRole("button", { name: "Status: open, change" }) });
    const row = await screen.findByRole("menuitemradio", { name: "in progress" });
    await user.pointer({ target: row });
    await user.pointer({ keys: "[/MouseLeft]", target: row });
    expect(onChange).not.toHaveBeenCalled();
    await user.click(await screen.findByRole("menuitemradio", { name: "done" }));
    expect(onChange).toHaveBeenCalledWith("done");
  });

  it("the keyboard picks with Enter on one press in a picker", async () => {
    const onChange = vi.fn();
    render(<Priority value="P2" onChange={onChange} />);
    screen.getByRole("button", { name: "Priority P2, change" }).focus();
    await userEvent.keyboard("{Enter}");
    await screen.findByRole("menu");
    await userEvent.keyboard("{ArrowDown}{Enter}");
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("opening the picker writes nothing; Escape closes it without a pick", async () => {
    const onChange = vi.fn();
    render(<TaskStatus status="open" onChange={onChange} />);
    await userEvent.click(screen.getByRole("button", { name: "Status: open, change" }));
    await screen.findByRole("menu");
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByRole("menu")).toBeNull();
    expect(onChange).not.toHaveBeenCalled();
  });

  it("a compact selector keeps the full wording as its tooltip", () => {
    render(<TaskStatus status="waiting" compact onChange={() => undefined} />);
    expect(screen.getByRole("button", { name: "Status: waiting for owner, change" }).closest("[title]")!.getAttribute("title")).toBe("waiting for owner");
  });

  it("the keyboard picks with Enter: arrows move, Escape closes", async () => {
    const onChange = vi.fn();
    render(<TaskStatus status="open" onChange={onChange} />);
    const button = screen.getByRole("button", { name: "Status: open, change" });
    button.focus();
    await userEvent.keyboard("{Enter}");
    await screen.findByRole("menu");
    await userEvent.keyboard("{ArrowDown}{Enter}");
    expect(onChange).toHaveBeenCalledWith("in_progress");
    // The menu hands focus back a tick later; an Enter before that reaches nothing.
    await waitFor(() => {
      expect(screen.queryByRole("menu")).toBeNull();
      expect(document.activeElement).toBe(button);
    });
    await userEvent.keyboard("{Enter}");
    await screen.findByRole("menu");
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByRole("menu")).toBeNull();
  });
});

describe("Priority", () => {
  it.each(["P0", "P2", "P4"] as const)("%s: text and class", (value) => {
    const { container } = render(<Priority value={value} />);
    const el = container.querySelector(".ah-priority") as HTMLElement;
    expect(el.className).toContain(`ah-priority--${value.toLowerCase()}`);
    expect(el.textContent).toBe(value);
    expect(el.getAttribute("aria-label")).toBe(`Priority ${value}`);
  });

  it("with onChange it lists P0 to P4, the ends noted, the current checked", async () => {
    const onChange = vi.fn();
    render(<Priority value="P1" onChange={onChange} />);
    await userEvent.click(screen.getByRole("button", { name: "Priority P1, change" }));
    const menu = await screen.findByRole("menu", { name: "Priority P1, change" });
    expect(
      within(menu)
        .getAllByRole("menuitemradio")
        .map((i) => i.textContent),
    ).toEqual(["P0most urgent", "P1", "P2", "P3", "P4least urgent"]);
    expect(within(menu).getByRole("menuitemradio", { name: /^P1/ }).getAttribute("aria-checked")).toBe("true");
    await userEvent.click(within(menu).getByRole("menuitemradio", { name: /^P3/ }));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onChange).toHaveBeenCalledWith("P3");
    expect(screen.queryByRole("menu")).toBeNull();
  });
});

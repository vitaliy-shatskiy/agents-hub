// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { EmptyState } from "./EmptyState";

describe("EmptyState", () => {
  it("holds the icon, title, sentence, action and hints in the README's order", () => {
    const { container } = render(
      <EmptyState
        icon="info-filled"
        title="No tasks yet"
        actions={<button type="button">New task</button>}
        hints={[
          { keys: "Ctrl K", label: "search" },
          { keys: "N", label: "new task" },
        ]}
      >
        Create a task or import them from a repository.
      </EmptyState>,
    );
    const body = container.querySelector(".ah-emptystate__body") as HTMLElement;
    expect([...body.children].map((c) => c.className.split(" ")[0])).toEqual(["ah-emptystate__icon", "ah-emptystate__title", "ah-emptystate__text", "ah-emptystate__actions", "ah-hints"]);
    expect(screen.getByRole("heading", { name: "No tasks yet" })).toBeTruthy();
    expect(container.querySelectorAll(".ah-hints__item")).toHaveLength(2);
    expect(container.querySelectorAll(".ah-keys > .ah-kbd")).toHaveLength(2);
  });

  it("leaves out what is not given", () => {
    const { container } = render(<EmptyState title="Nothing selected" />);
    expect(container.querySelector(".ah-emptystate__icon")).toBeNull();
    expect(container.querySelector(".ah-emptystate__text")).toBeNull();
    expect(container.querySelector(".ah-hints")).toBeNull();
  });

  it("a hint with onClick is a button", async () => {
    const onClick = vi.fn();
    render(<EmptyState title="t" hints={[{ keys: "Esc", label: "clear filter", onClick }]} />);
    await userEvent.click(screen.getByRole("button", { name: /clear filter/ }));
    expect(onClick).toHaveBeenCalledTimes(1);
  });
});

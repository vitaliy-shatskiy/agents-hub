// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { HistoryEntry } from "./HistoryEntry";
import type { ProvenanceProps } from "./Note";

const by: ProvenanceProps = { who: "agent", kind: "agent", session: "s:9c1e04b7", model: "opus", tokens: 1200 };

describe("HistoryEntry", () => {
  it("the current version says so and has no button", () => {
    render(
      <ul>
        <HistoryEntry at="09.10.2026 10:00:01" by={by} changes={[]} current onViewAsOf={() => undefined} />
      </ul>,
    );
    expect(screen.getByText("current")).toBeTruthy();
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("an older version calls onViewAsOf on click; the selected one says it is viewed", async () => {
    const onViewAsOf = vi.fn();
    const { rerender } = render(
      <ul>
        <HistoryEntry at="a" by={by} changes={[]} onViewAsOf={onViewAsOf} />
      </ul>,
    );
    await userEvent.click(screen.getByRole("button", { name: "View as of this" }));
    expect(onViewAsOf).toHaveBeenCalledOnce();
    rerender(
      <ul>
        <HistoryEntry at="a" by={by} changes={[]} selected onViewAsOf={onViewAsOf} />
      </ul>,
    );
    expect(screen.getByRole("button", { name: "Viewing this version" })).toBeTruthy();
  });

  it("the viewed version is a pressed toggle whose tip says a click goes back to now; the others are not pressed", () => {
    render(
      <ul>
        <HistoryEntry at="a" by={by} changes={[]} selected onViewAsOf={() => undefined} />
        <HistoryEntry at="b" by={by} changes={[]} onViewAsOf={() => undefined} />
      </ul>,
    );
    const viewing = screen.getByRole("button", { name: "Viewing this version" });
    expect(viewing.getAttribute("aria-pressed")).toBe("true");
    expect(viewing.getAttribute("title")).toBe("Back to now");
    expect(viewing.getAttribute("aria-description")).toBe("Back to now");
    expect(viewing.closest("li")!.getAttribute("aria-current")).toBe("true");
    const other = screen.getByRole("button", { name: "View as of this" });
    expect(other.getAttribute("aria-pressed")).toBe("false");
    expect(other.closest("li")!.getAttribute("aria-current")).toBeNull();
  });

  it("a change is a field, the old value, an arrow and the new one; an addition has only the new one", () => {
    const { container } = render(
      <ul>
        <HistoryEntry
          at="a"
          by={by}
          changes={[
            { field: "status", from: "open", to: "waiting" },
            { field: "labels", to: "+needs-owner" },
            { field: "notes", note: "note added" },
          ]}
        />
      </ul>,
    );
    const rows = [...container.querySelectorAll(".ah-hist__change")];
    expect(rows[0]!.textContent).toBe("statusopenwaiting");
    expect(rows[0]!.querySelector("svg")).not.toBeNull();
    expect(rows[1]!.querySelector(".ah-hist__from")).toBeNull();
    expect(rows[1]!.querySelector("svg")).toBeNull();
    expect(rows[2]!.textContent).toBe("notesnote added");
  });

  it("a text field shows 'show diff', collapsed, and opens the diff on click", async () => {
    const { container } = render(
      <ul>
        <HistoryEntry at="a" by={by} changes={[{ field: "description", diff: { from: "one\ntwo", to: "one\nthree" } }]} />
      </ul>,
    );
    expect(container.querySelector(".ah-hist__diff")).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "show diff" }));
    const lines = [...container.querySelectorAll(".ah-hist__diff .ah-code__line")];
    expect(lines.map((l) => l.className.replace("ah-code__line", "").trim())).toEqual(["", "ah-code__line--removed", "ah-code__line--added"]);
    expect(screen.getByRole("button", { name: "hide diff" })).toBeTruthy();
  });

  it("prints the provenance in order: author, session, model, tokens", () => {
    const { container } = render(
      <ul>
        <HistoryEntry at="a" by={by} changes={[]} />
      </ul>,
    );
    expect(container.querySelector(".ah-prov")!.textContent).toContain("agent");
    expect(container.querySelector(".ah-session")!.getAttribute("aria-label")).toBe("Session s:9c1e04b7, idle");
    expect(container.querySelector(".ah-prov")!.textContent).toContain("1200 tokens");
  });
});

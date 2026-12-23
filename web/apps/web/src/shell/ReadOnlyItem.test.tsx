// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { ReadOnlyItem, type ReadOnlyLink } from "./ReadOnlyItem";

const now = new Date(2026, 9, 6, 10, 12);
const until = new Date(2026, 9, 6, 11, 12);
const made = new Date(2026, 9, 6, 10, 12).toISOString();

async function rows(link: ReadOnlyLink) {
  render(<ReadOnlyItem until={until} ended={false} agent="owner" now={now} link={link} />);
  await userEvent.click(screen.getByRole("button"));
  const dialog = await screen.findByRole("dialog");
  return [...dialog.querySelectorAll("dt")].map((dt) => `${dt.textContent ?? ""}: ${dt.nextElementSibling?.textContent ?? ""}`);
}

describe("ReadOnlyItem popover", () => {
  it("Agent with its short session, Link made with when and by whom, then Ends", async () => {
    const shown = await rows({ agent: "planner", agentSession: "b2e6f013-1111-2222-3333-444455556666", linkMadeAt: made, linkMadeBy: "owner" });
    expect(shown).toEqual(["Agent: planner, s:b2e6f013", "Link made: 06.10.2026 10:12, by the owner", "Ends: 06.10.2026 11:12, in 1 h 0 min"]);
  });

  it("a maker other than the owner is named, an agent without a session has no s: part", async () => {
    const shown = await rows({ agent: "planner", agentSession: null, linkMadeAt: made, linkMadeBy: "hub" });
    expect(shown.slice(0, 2)).toEqual(["Agent: planner", "Link made: 06.10.2026 10:12, by hub"]);
  });

  it("an older link (no agent, session or maker; the hub still derives when it was made): the viewer's name, Link made without a maker", async () => {
    const shown = await rows({ agent: null, agentSession: null, linkMadeAt: made, linkMadeBy: null });
    expect(shown).toEqual(["Agent: owner", "Link made: 06.10.2026 10:12", "Ends: 06.10.2026 11:12, in 1 h 0 min"]);
  });
});

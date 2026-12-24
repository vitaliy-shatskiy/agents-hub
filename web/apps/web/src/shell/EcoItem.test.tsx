// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { EcoItem } from "./EcoItem";

const now = new Date(2026, 9, 9, 10, 12);
const midnight = new Date(2026, 9, 10, 0, 0).toISOString();
const started = new Date(2026, 9, 9, 9, 30).toISOString();

describe("EcoItem (D107)", () => {
  it("no mode, no item", () => {
    const { container } = render(<EcoItem eco={null} now={now} />);
    expect(container.innerHTML).toBe("");
  });

  it("the end in the label, the countdown in the name and the tooltip", () => {
    render(<EcoItem eco={{ until: midnight, since: started }} now={now} />);
    const button = screen.getByRole("button");
    expect(button.textContent).toBe("Eco until 00:00");
    expect(button.getAttribute("aria-label")).toBe("Eco until 00:00, Eco ends at 00:00, in 13 h 48 min");
    expect(screen.getByRole("tooltip", { hidden: true }).textContent).toBe("Eco ends at 00:00, in 13 h 48 min");
  });

  it("a click shows what it restricts and when it ends; nothing in it switches the mode", async () => {
    render(<EcoItem eco={{ until: midnight, since: started }} now={now} />);
    await userEvent.click(screen.getByRole("button"));
    const dialog = await screen.findByRole("dialog");
    expect(dialog.textContent).toContain("The hub keeps working. Only an emergency stops the embedding of new facts.");
    expect([...dialog.querySelectorAll(".ah-mono")].map((e) => e.textContent)).toEqual(["10.10.2026 00:00", "09.10.2026 09:30"]);
    expect(dialog.textContent).toContain("Started");
    expect(dialog.textContent).toContain("Switched outside the site - end it where it was started.");
    expect(dialog.querySelectorAll("button, input")).toHaveLength(0);
  });

  it("an open-ended mode says so", () => {
    render(<EcoItem eco={{ until: null, since: null }} now={now} />);
    expect(screen.getByRole("button").textContent).toBe("Eco on");
  });
});

// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { AppearancePage } from "./AppearancePage";
import { pageOf } from "./SettingsScreen";

describe("Settings > Appearance", () => {
  it("the theme as a SegmentedControl in the store the gear menu uses", async () => {
    render(<AppearancePage />);
    const system = screen.getByRole("radio", { name: "System" });
    expect(system.getAttribute("aria-checked")).toBe("true");
    await userEvent.click(screen.getByRole("radio", { name: "Dark" }));
    expect(localStorage.getItem("agents-hub.theme")).toBe("dark");
    expect(document.documentElement.getAttribute("data-theme")).toBe("dark");
    await userEvent.click(system);
    expect(localStorage.getItem("agents-hub.theme")).toBeNull();
  });

  it("/settings/passkeys is Passkeys; /settings and any other page Appearance", () => {
    expect(pageOf("/settings/passkeys")).toBe("passkeys");
    expect(pageOf("/settings")).toBe("appearance");
    expect(pageOf("/settings/nowhere?x=1")).toBe("appearance");
  });
});

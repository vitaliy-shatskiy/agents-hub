// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { location$, placeOf, places } from "../routes";
import { ToolStripe } from "./ToolStripe";

beforeEach(() => {
  window.matchMedia = vi.fn(() => ({ matches: false }) as MediaQueryList);
  history.replaceState(null, "", "/tasks");
  location$.set("/tasks");
});

describe("ToolStripe (D117)", () => {
  it("holds the five places and the settings gear, nothing else", () => {
    render(<ToolStripe active="tasks" places={places} />);
    const nav = screen.getByRole("navigation", { name: "Tool windows" });
    const names = within(nav)
      .getAllByRole("button")
      .map((b) => b.getAttribute("aria-label"));
    expect(names).toEqual(["Tasks", "Facts", "Graph", "Atlas", "Agents", "Settings"]);
    expect(within(nav).getByRole("button", { name: "Agents" }).getAttribute("aria-keyshortcuts")).toBe("Alt+5");
    expect(nav.querySelector('[role="separator"]')).toBeNull();
    expect(within(nav).getByRole("button", { name: "Tasks" }).getAttribute("aria-pressed")).toBe("true");
    expect(within(nav).getByRole("button", { name: "Facts" }).getAttribute("aria-pressed")).toBe("false");
    expect([...nav.querySelectorAll(".ah-stripe__btn--focused")].map((b) => b.getAttribute("aria-label"))).toEqual(["Tasks"]);
  });

  it("on the Settings screen the gear shows the place (current, the accent fill), never pressed", () => {
    render(<ToolStripe active="settings" places={places} />);
    const gear = screen.getByRole("button", { name: "Settings" });
    expect(gear.getAttribute("aria-current")).toBe("page");
    expect(gear.hasAttribute("aria-pressed")).toBe(false);
    expect(gear.className).toContain("ah-stripe__btn--focused");
  });

  it("a click and Alt+n go to the place", async () => {
    render(<ToolStripe active="tasks" places={places} />);
    await userEvent.click(screen.getByRole("button", { name: "Graph" }));
    expect(location$.get()).toBe("/graph");
    fireEvent.keyDown(window, { key: "2", code: "Digit2", altKey: true });
    expect(location$.get()).toBe("/facts");
    fireEvent.keyDown(window, { key: "5", code: "Digit5", altKey: true });
    expect(location$.get()).toBe("/agents");
    expect(placeOf(location$.get()).id).toBe("agents");
  });

  it("Alt+digit goes by the physical key: another layout's character on Digit3 still opens Graph", () => {
    render(<ToolStripe active="tasks" places={places} />);
    fireEvent.keyDown(window, { key: '"', code: "Digit3", altKey: true });
    expect(location$.get()).toBe("/graph");
  });

  it("/ is Tasks; a sub-path keeps its place", () => {
    expect(placeOf("/").id).toBe("tasks");
    expect(placeOf("/atlas/landscape?zoom=far").id).toBe("atlas");
  });
});

describe("ThemeMenu", () => {
  it("a pick is stored as the design system stores it and repaints at once; System stores nothing", async () => {
    render(<ToolStripe active="tasks" places={places} />);
    await userEvent.click(screen.getByRole("button", { name: "Settings" }));
    const menu = await screen.findByRole("menu");
    expect(
      within(menu)
        .getAllByRole("menuitemradio")
        .map((i) => i.textContent),
    ).toEqual(["System (dark now)", "Light", "Dark"]);
    expect(within(menu).getByRole("menuitemradio", { name: "System (dark now)" }).getAttribute("aria-checked")).toBe("true");
    const light = within(menu).getByRole("menuitemradio", { name: "Light" });
    await userEvent.click(light);
    expect(light.className).toContain("ah-menu__item--active");
    expect(localStorage.getItem("agents-hub.theme")).toBeNull();
    expect(screen.getByRole("menu")).toBeTruthy();
    await userEvent.click(light);
    expect(localStorage.getItem("agents-hub.theme")).toBe("light");
    expect(document.documentElement.getAttribute("data-theme")).toBe("light");
    expect(screen.queryByRole("menu")).toBeNull();

    await userEvent.click(screen.getByRole("button", { name: "Settings" }));
    const system = within(await screen.findByRole("menu")).getByRole("menuitemradio", { name: "System (dark now)" });
    await userEvent.click(system);
    expect(localStorage.getItem("agents-hub.theme")).toBe("light");
    await userEvent.keyboard("{Enter}");
    expect(localStorage.getItem("agents-hub.theme")).toBeNull();
    expect(document.documentElement.hasAttribute("data-theme")).toBe(false);
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("hover never selects: the pointer over a row leaves it unselected", async () => {
    render(<ToolStripe active="tasks" places={places} />);
    await userEvent.click(screen.getByRole("button", { name: "Settings" }));
    const dark = within(await screen.findByRole("menu")).getByRole("menuitemradio", { name: "Dark" });
    await userEvent.hover(dark);
    expect(dark.className).not.toContain("ah-menu__item--active");
    await userEvent.keyboard("{Enter}");
    expect(localStorage.getItem("agents-hub.theme")).toBeNull();
  });
});

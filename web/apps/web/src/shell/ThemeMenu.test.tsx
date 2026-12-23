// @vitest-environment jsdom
import { fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { location$ } from "../routes";
import { ThemeMenu } from "./ThemeMenu";

beforeEach(() => {
  window.matchMedia = vi.fn(() => ({ matches: false }) as MediaQueryList);
  history.replaceState(null, "", "/tasks");
  location$.set("/tasks");
});

describe("ThemeMenu > Settings (D117)", () => {
  it("Ctrl+Alt+S opens Settings", () => {
    render(<ThemeMenu />);
    fireEvent.keyDown(window, { key: "s", code: "KeyS", ctrlKey: true });
    expect(location$.get()).toBe("/tasks");
    fireEvent.keyDown(window, { key: "s", code: "KeyS", ctrlKey: true, altKey: true });
    expect(location$.get()).toBe("/settings");
  });

  it("Settings... sits under a separator with its shortcut and opens the screen", async () => {
    render(<ThemeMenu />);
    await userEvent.click(screen.getByRole("button", { name: "Settings" }));
    const menu = await screen.findByRole("menu");
    expect(within(menu).getAllByRole("menuitemradio")).toHaveLength(3);
    expect(within(menu).getByRole("separator")).toBeTruthy();
    const item = within(menu).getByRole("menuitem", { name: /^Settings\.\.\./ });
    expect(item.textContent).toContain("Ctrl+Alt+S");
    await userEvent.click(item);
    await userEvent.click(item);
    expect(location$.get()).toBe("/settings");
    expect(screen.queryByRole("menu")).toBeNull();
  });
});

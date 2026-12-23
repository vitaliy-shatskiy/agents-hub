// @vitest-environment jsdom
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Dialog } from "./Dialog";

const open = (over: Partial<Parameters<typeof Dialog>[0]> = {}) => {
  const onClose = vi.fn();
  const onPress = vi.fn();
  render(
    <Dialog title="Drop task DEMO-1?" open onClose={onClose} primary={{ label: "Drop task", onPress }} {...over}>
      <p>body</p>
    </Dialog>,
  );
  return { onClose, onPress };
};

describe("Dialog", () => {
  it("is a named modal dialog", () => {
    open();
    expect(screen.getByRole("dialog", { name: "Drop task DEMO-1?" })).toBeTruthy();
  });

  it("initialFocus=cancel starts focus on Cancel", () => {
    open({ danger: true, initialFocus: "cancel" });
    expect(document.activeElement).toBe(screen.getByRole("button", { name: /^Cancel/ }));
  });

  it("initialFocus=primary starts focus on the primary", () => {
    open({ initialFocus: "primary" });
    expect(document.activeElement).toBe(screen.getByRole("button", { name: /^Drop task/ }));
  });

  it("Esc closes", async () => {
    const { onClose } = open({ initialFocus: "cancel" });
    await userEvent.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalled();
  });

  it("Ctrl+Enter presses the primary, Enter alone does not; a disabled primary is not pressed", async () => {
    const { onPress } = open({ initialFocus: "cancel" });
    await userEvent.keyboard("{Enter}");
    expect(onPress).not.toHaveBeenCalled();
    await userEvent.keyboard("{Control>}{Enter}{/Control}");
    expect(onPress).toHaveBeenCalledOnce();
  });

  it("a disabled primary ignores Ctrl+Enter", async () => {
    const onPress = vi.fn();
    open({ primary: { label: "Drop task", onPress, disabled: true }, initialFocus: "cancel" });
    await userEvent.keyboard("{Control>}{Enter}{/Control}");
    expect(onPress).not.toHaveBeenCalled();
  });

  it("the primary is the leftmost button of the footer and danger styles it", () => {
    open({ danger: true });
    const buttons = [...document.querySelectorAll(".ah-dialog__footer button")];
    expect(buttons[0]!.textContent).toContain("Drop task");
    expect(buttons[0]!.className).toContain("ah-btn--danger");
    expect(buttons[1]!.textContent).toContain("Cancel");
  });

  it("footerStart sits first in the footer, before the buttons; the primary takes an icon", () => {
    open({ footerStart: <span>Confirm in Windows Hello...</span>, primary: { label: "Remove with passkey", onPress: vi.fn(), icon: "permission" } });
    const footer = document.querySelector(".ah-dialog__footer")!;
    expect(footer.firstElementChild!.className).toBe("ah-dialog__footer-start");
    expect(footer.firstElementChild!.textContent).toBe("Confirm in Windows Hello...");
    const primary = screen.getByRole("button", { name: /^Remove with passkey/ });
    expect(primary.firstElementChild!.tagName.toLowerCase()).toBe("svg");
  });

  it("without footerStart and icon the footer holds the buttons only and the primary no glyph", () => {
    open();
    expect(document.querySelector(".ah-dialog__footer-start")).toBeNull();
    expect(screen.getByRole("button", { name: /^Drop task/ }).querySelector("svg")).toBeNull();
  });

  it("without row the footer is as before: the primary, then Cancel, no tooltip, no description", () => {
    open();
    const footer = document.querySelector(".ah-dialog__footer")!;
    expect([...footer.children].map((c) => c.tagName.toLowerCase())).toEqual(["button", "button"]);
    const [primary, cancel] = [...footer.querySelectorAll("button")];
    expect(primary!.textContent).toBe("Drop task");
    expect(cancel!.textContent).toBe("CancelEsc");
    for (const b of [primary!, cancel!]) {
      expect(b.getAttribute("title")).toBeNull();
      expect(b.getAttribute("aria-description")).toBeNull();
    }
  });

  it("row: one row, Cancel leftmost, the row's choices, the primary rightmost; each tip is the tooltip and the description; Ctrl+Enter is the primary", async () => {
    const other = vi.fn();
    const onPress = vi.fn();
    open({
      primary: { label: "Answer and close", onPress, tip: "Closes it" },
      row: [
        { label: "Drop", onPress: other, danger: true, tip: "Drops it" },
        { label: "Keep open", onPress: other, tip: "Keeps it open" },
      ],
      initialFocus: "cancel",
    });
    const buttons = [...document.querySelectorAll<HTMLButtonElement>(".ah-dialog__footer button")];
    expect(buttons.map((b) => b.textContent)).toEqual(["CancelEsc", "Drop", "Keep open", "Answer and close"]);
    expect(buttons.every((b) => b.parentElement === buttons[0]!.parentElement)).toBe(true);
    expect(screen.getByRole("button", { name: "Drop" }).getAttribute("aria-description")).toBe("Drops it");
    expect(screen.getByRole("button", { name: "Keep open" }).getAttribute("title")).toBe("Keeps it open");
    const primary = screen.getByRole("button", { name: "Answer and close" });
    expect(primary.getAttribute("title")).toBe("Closes it");
    expect(primary.getAttribute("aria-description")).toBe("Closes it");
    await userEvent.click(screen.getByRole("button", { name: "Keep open" }));
    expect(other).toHaveBeenCalledOnce();
    expect(onPress).not.toHaveBeenCalled();
    await userEvent.keyboard("{Control>}{Enter}{/Control}");
    expect(onPress).toHaveBeenCalledOnce();
  });

  it("renders nothing when closed", () => {
    open({ open: false });
    expect(screen.queryByRole("dialog")).toBeNull();
  });
});

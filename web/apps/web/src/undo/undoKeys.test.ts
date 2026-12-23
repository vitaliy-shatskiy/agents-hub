// @vitest-environment jsdom
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { forgetKeyboardLayout, readKeyboardLayout } from "../ui/shortcut";
import { undoKey } from "./undoKeys";

const key = (k: string, code: string, over: Partial<{ shiftKey: boolean; ctrlKey: boolean; metaKey: boolean; altKey: boolean; target: EventTarget | null }> = {}) => ({
  key: k,
  code,
  shiftKey: false,
  ctrlKey: true,
  metaKey: false,
  altKey: false,
  target: null,
  ...over,
});
const layout = async (a: string, e: string, s: string, f: string) => {
  vi.stubGlobal("navigator", {
    keyboard: {
      getLayoutMap: () =>
        Promise.resolve(
          new Map([
            ["KeyA", a],
            ["KeyE", e],
            ["KeyS", s],
            ["KeyF", f],
          ]),
        ),
    },
  });
  await readKeyboardLayout();
};

beforeEach(() => forgetKeyboardLayout());
afterEach(() => vi.unstubAllGlobals());

describe("undoKey: the site's undo keys", () => {
  it("Ctrl+Z undoes on EN, on UK (the key types я) and on AZERTY (the key that types z)", async () => {
    expect(undoKey(key("z", "KeyZ"))).toBe("undo");
    await layout("ф", "у", "і", "а");
    expect(undoKey(key("я", "KeyZ"))).toBe("undo");
    await layout("q", "e", "s", "f"); // AZERTY: z sits on the US W key.
    expect(undoKey(key("z", "KeyW"))).toBe("undo");
    expect(undoKey(key("w", "KeyZ"))).toBeNull();
    expect(undoKey(key("z", "KeyZ", { ctrlKey: false, metaKey: true }))).toBe("undo");
  });

  it("Ctrl+Shift+Z and Ctrl+Y redo", () => {
    expect(undoKey(key("Z", "KeyZ", { shiftKey: true }))).toBe("redo");
    expect(undoKey(key("y", "KeyY"))).toBe("redo");
    expect(undoKey(key("Y", "KeyY", { shiftKey: true }))).toBeNull();
  });

  it("not without Ctrl, not with Alt, and never in a text field (its own undo stays)", () => {
    expect(undoKey(key("z", "KeyZ", { ctrlKey: false }))).toBeNull();
    expect(undoKey(key("z", "KeyZ", { altKey: true }))).toBeNull();
    for (const tag of ["input", "textarea", "select"]) expect(undoKey(key("z", "KeyZ", { target: document.createElement(tag) }))).toBeNull();
    const editable = document.createElement("div");
    editable.contentEditable = "true";
    Object.defineProperty(editable, "isContentEditable", { value: true });
    expect(undoKey(key("z", "KeyZ", { target: editable }))).toBeNull();
    expect(undoKey(key("z", "KeyZ", { target: document.createElement("button") }))).toBe("undo");
  });
});

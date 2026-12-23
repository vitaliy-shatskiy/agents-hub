// @vitest-environment jsdom
import { readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { forgetKeyboardLayout, pressedKey, readKeyboardLayout } from "./shortcut";

const ev = (key: string, code: string, shiftKey = false) => ({ key, code, shiftKey });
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
const ru = () => layout("ф", "у", "ы", "а");
const uk = () => layout("ф", "у", "і", "а");

beforeEach(() => forgetKeyboardLayout());
afterEach(() => vi.unstubAllGlobals());

describe("pressedKey: a shortcut in any keyboard layout", () => {
  it("a letter by its physical key: RU and UK type Cyrillic there", () => {
    expect(pressedKey(ev("у", "KeyE"), ["e", "s"])).toBe("e");
    expect(pressedKey(ev("ы", "KeyS"), ["e", "s"])).toBe("s");
    expect(pressedKey(ev("і", "KeyS"), ["e", "s"])).toBe("s");
    expect(pressedKey(ev("С", "KeyC", true), ["c"])).toBe("c");
    expect(pressedKey(ev("E", "KeyE", true), ["e"])).toBe("e");
    expect(pressedKey(ev("у", "KeyE"), ["s"])).toBeNull();
  });

  it("the typed character first: a key that types a shortcut's character is that shortcut", () => {
    // German QWERTZ types "-" on the US "/" key: it is the "-" shortcut, not "/".
    expect(pressedKey(ev("-", "Slash"), ["/", "-"])).toBe("-");
    // RU and UK type "/" on Shift+\ and "?" on Shift+7.
    expect(pressedKey(ev("/", "Backslash", true), ["/"])).toBe("/");
    expect(pressedKey(ev("?", "Digit7", true), ["?", "7"])).toBe("?");
  });

  it("on a Latin layout a printable ASCII character decides alone: its own key never fires a shortcut by its position", async () => {
    await layout("q", "e", "s", "f"); // AZERTY
    expect(pressedKey(ev("z", "KeyW"), ["w"])).toBeNull(); // AZERTY Ctrl+Z is no Ctrl+W
    await layout("a", "e", "s", "f"); // QWERTZ
    expect(pressedKey(ev("-", "Slash"), ["/"])).toBeNull();
    await layout("a", ".", "o", "u"); // Dvorak: KeyE types "."
    expect(pressedKey(ev(".", "KeyE"), ["e"])).toBeNull();
    expect(pressedKey(ev(".", "Slash"), ["/"])).toBeNull();
    // a key that types no ASCII character is read by its position
    expect(pressedKey(ev("Dead", "KeyE"), ["e"])).toBe("e");
    expect(pressedKey(ev("Unidentified", "KeyE"), ["e"])).toBe("e");
    expect(pressedKey(ev("˙", "KeyH"), ["h"])).toBe("h");
  });

  it("on a non-Latin layout (RU, UK) every key is read by its position: the US / key types . there", async () => {
    for (const set of [ru, uk]) {
      forgetKeyboardLayout();
      await set();
      expect(pressedKey(ev(".", "Slash"), ["/"])).toBe("/");
      expect(pressedKey(ev(",", "Slash", true), ["?", "/"])).toBe("?");
      expect(pressedKey(ev("/", "Backslash", true), ["/"])).toBe("/");
      expect(pressedKey(ev("-", "Minus"), ["/", "-"])).toBe("-");
    }
  });

  it("the layout unknown (no Keyboard Map API: Firefox, an insecure context): the ASCII rule", () => {
    vi.stubGlobal("navigator", {});
    expect(pressedKey(ev(".", "Slash"), ["/"])).toBeNull();
    expect(pressedKey(ev("z", "KeyW"), ["w"])).toBeNull();
    expect(pressedKey(ev("у", "KeyE"), ["e"])).toBe("e");
  });

  it("a letter key pressed tells the layout at once (a switch before the map is read again); a Dvorak punctuation key does not", () => {
    vi.stubGlobal("navigator", {});
    pressedKey(ev("у", "KeyE"), []);
    expect(pressedKey(ev(".", "Slash"), ["/"])).toBe("/");
    pressedKey(ev("e", "KeyE"), []);
    expect(pressedKey(ev(".", "Slash"), ["/"])).toBeNull();
    pressedKey(ev(".", "KeyE"), []); // Dvorak: a Latin layout all the same
    expect(pressedKey(ev(".", "Slash"), ["/"])).toBeNull();
  });

  it("a key released reads the layout again (the switch keys Alt+Shift fire no layout event)", async () => {
    const getLayoutMap = vi.fn(() =>
      Promise.resolve(
        new Map([
          ["KeyA", "ф"],
          ["KeyE", "у"],
          ["KeyS", "ы"],
          ["KeyF", "а"],
        ]),
      ),
    );
    vi.stubGlobal("navigator", { keyboard: { getLayoutMap } });
    pressedKey(ev("Shift", "ShiftLeft"), []);
    await readKeyboardLayout();
    const before = getLayoutMap.mock.calls.length;
    window.dispatchEvent(new KeyboardEvent("keyup", { key: "Shift", code: "ShiftLeft" }));
    await readKeyboardLayout();
    expect(getLayoutMap.mock.calls.length).toBeGreaterThan(before);
    expect(pressedKey(ev(".", "Slash"), ["/"])).toBe("/");
  });

  it("digits, + and -: the numpad", () => {
    expect(pressedKey(ev("3", "Numpad3"), ["3"])).toBe("3");
    expect(pressedKey(ev("End", "Numpad1"), ["1"])).toBeNull(); // NumLock off: End, not 1
    expect(pressedKey(ev("&", "Digit1"), ["1"])).toBeNull(); // AZERTY: the digit needs Shift
    expect(pressedKey(ev("!", "Digit1", true), ["1"])).toBeNull();
    expect(pressedKey(ev("+", "Equal", true), ["+", "-"])).toBe("+");
    expect(pressedKey(ev("+", "NumpadAdd"), ["+"])).toBe("+");
    expect(pressedKey(ev("=", "Equal"), ["+"])).toBeNull();
  });

  it("an event without a code (a synthetic or virtual-keyboard event) is read by its key", () => {
    expect(pressedKey(ev("e", ""), ["e"])).toBe("e");
    expect(pressedKey({ key: "E" }, ["e"])).toBe("e");
    expect(pressedKey({ key: "у" }, ["e"])).toBeNull();
  });

  it("named keys are no shortcut characters", () => {
    expect(pressedKey(ev("Enter", "Enter"), ["e"])).toBeNull();
    expect(pressedKey(ev("Escape", "Escape"), ["e"])).toBeNull();
  });
});

describe("no shortcut reads a printable character from KeyboardEvent.key alone", () => {
  const src = join(import.meta.dirname, "..");
  const files = (dir: string): string[] =>
    readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
      const p = join(dir, e.name);
      if (e.isDirectory()) return e.name === "__generated__" || e.name === "design" ? [] : files(p);
      return /\.tsx?$/.test(e.name) && !/\.test\.tsx?$/.test(e.name) ? [p] : [];
    });
  // A printable character compared with the key, directly or through a copy of it.
  const direct = /\.key(\.to(Lower|Upper)Case\(\))?\s*[!=]==?\s*"[^" ]"|\]\.(indexOf|includes)\(\w+\.key\b/;
  const copies = (text: string) => [...text.matchAll(/(?:const|let)\s+(\w+)\s*=\s*\w+\.key\b/g)].map((m) => m[1]!);
  const offending = (text: string) => {
    const vars = copies(text).map((v) => new RegExp(`\\b${v}\\s*[!=]==?\\s*"[^" ]"|\\.test\\(${v}\\)`));
    return text.split("\n").flatMap((line, i) => (direct.test(line) || vars.some((v) => v.test(line)) ? [i + 1] : []));
  };

  it("every letter, digit and symbol shortcut goes through pressedKey", () => {
    const all = files(src);
    expect(all.length).toBeGreaterThan(100);
    const offenders = all.flatMap((f) => offending(readFileSync(f, "utf8")).map((n) => `${relative(src, f).replaceAll("\\", "/")}:${n}`));
    expect(offenders).toEqual([]);
  });

  it("the pattern catches the base's reads (positive control)", () => {
    for (const text of [
      'if (e.key === "f") x();',
      'e.key.toLowerCase() !== "b"',
      'const at = ["1", "2"].indexOf(e.key);',
      'const k = e.key;\nelse if (k === "r" || k === "R")',
      "const k = e.key;\nif (/^[1-3]$/.test(k))",
      'const key = e.key.length === 1 ? e.key.toLowerCase() : e.key;\nif (key === "j")',
    ])
      expect(offending(text), text).not.toEqual([]);
    for (const text of ['if (e.key === "Escape") x();', 'e.key === "Enter"', 'e.key === " "', 'const k = e.key;\nif (k === "Enter")', 'const k = pressedKey(e, ["r"]);\nif (k === "r")']) expect(offending(text), text).toEqual([]);
  });
});

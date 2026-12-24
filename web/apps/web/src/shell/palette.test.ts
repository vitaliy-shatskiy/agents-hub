import { describe, expect, it } from "vitest";
import { opensPalette, paletteSources, registeredGroups, registerPaletteGroup } from "./palette";

const group = (title: string) => ({ title, items: [] });

describe("registerPaletteGroup", () => {
  it("adds groups in order and removes the one it returned", () => {
    const off1 = registerPaletteGroup(group("one"));
    const off2 = registerPaletteGroup(group("two"));
    expect(registeredGroups(paletteSources.get(), "").map((g) => g.title)).toEqual(["one", "two"]);
    off1();
    expect(registeredGroups(paletteSources.get(), "").map((g) => g.title)).toEqual(["two"]);
    off2();
    expect(paletteSources.get()).toEqual([]);
  });

  it("a group that is a function gets the typed query", () => {
    const off = registerPaletteGroup((q) => group(`search ${q}`));
    expect(registeredGroups(paletteSources.get(), "abc").map((g) => g.title)).toEqual(["search abc"]);
    off();
  });

  it("registering the same group twice keeps two entries; each remover takes only its own", () => {
    const g = (q: string) => group(q);
    const offA = registerPaletteGroup(g);
    const offB = registerPaletteGroup(g);
    expect(paletteSources.get()).toHaveLength(2);
    offA();
    expect(paletteSources.get()).toHaveLength(1);
    offB();
    expect(paletteSources.get()).toHaveLength(0);
  });
});

describe("opensPalette", () => {
  const k = (key: string, code: string, extra: Partial<KeyboardEvent> = {}) => ({ key, code, ctrlKey: true, metaKey: false, altKey: false, ...extra });
  it("Ctrl+K by the physical key: the Latin k and the Cyrillic л on KeyK open it, Alt or another key never", () => {
    expect(opensPalette(k("k", "KeyK"))).toBe(true);
    expect(opensPalette(k("л", "KeyK"))).toBe(true);
    expect(opensPalette(k("k", "KeyK", { ctrlKey: false, metaKey: true }))).toBe(true);
    expect(opensPalette(k("k", "KeyK", { altKey: true }))).toBe(false);
    expect(opensPalette(k("k", "KeyL"))).toBe(false);
  });
});

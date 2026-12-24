// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { clearLayout, layoutPrefix, moveKey, onLayoutReset, orderByLayout, parseScreenLayout, parseTableLayout, readLayout, resetScreenLayout, screenOfPlace, serializeTableLayout, writeLayout } from "./layoutStore";

const cols = (...keys: string[]) => keys.map((key) => ({ key }));

describe("layoutStore", () => {
  it("round-trips a value under aghub.layout.v1.<key>; clear forgets it", () => {
    expect(layoutPrefix).toBe("aghub.layout.v1.");
    writeLayout("t", { a: 1 });
    expect(localStorage.getItem(`${layoutPrefix}t`)).toBe('{"a":1}');
    expect(readLayout("t", (r) => r)).toEqual({ a: 1 });
    clearLayout("t");
    expect(readLayout("t", (r) => r)).toBeNull();
  });

  it("corrupted JSON reads as nothing stored, never throws", () => {
    localStorage.setItem(`${layoutPrefix}bad`, "{not json");
    expect(readLayout("bad", parseTableLayout)).toBeNull();
    localStorage.setItem(`${layoutPrefix}bad`, '"a string"');
    expect(readLayout("bad", parseTableLayout)).toBeNull();
  });

  it("keys of the first format are dropped on the first read, never read", async () => {
    localStorage.setItem("agents-hub.layout.tasks.list", JSON.stringify({ widths: { a: 1 } }));
    localStorage.setItem("agents-hub.layout.tasks", "300");
    vi.resetModules();
    const fresh = await import("./layoutStore");
    expect(fresh.readLayout("tasks.list", fresh.parseTableLayout)).toBeNull();
    expect(localStorage.getItem("agents-hub.layout.tasks.list")).toBeNull();
    expect(localStorage.getItem("agents-hub.layout.tasks")).toBeNull();
  });

  it("a stored table layout ({ w, order, cols }) keeps only well-formed parts and round-trips", () => {
    const parsed = parseTableLayout({ w: { a: 120.4, b: -3, c: "wide", d: Infinity }, order: ["a", 3, "b", "a"], cols: { a: "hide", b: "maybe" } });
    expect(serializeTableLayout(parsed!)).toEqual({ w: { a: 120 }, order: ["a", "b"], cols: { a: "hide" } });
    expect(parseTableLayout({ w: { a: 120.4, b: -3, c: "wide", d: Infinity }, order: ["a", 3, "b", "a"], cols: { a: "hide", b: "maybe" } })).toEqual({
      widths: { a: 120 },
      order: ["a", "b"],
      state: { a: "hide" },
    });
    expect(parseTableLayout([1, 2])).toBeNull();
  });

  it("a screen layout keeps only finite { left, right, inbox, split }", () => {
    expect(parseScreenLayout({ left: 300.6, right: "wide", inbox: NaN, split: 340, other: 5 })).toEqual({ left: 301, split: 340 });
    expect(parseScreenLayout(300)).toBeNull();
    expect(parseScreenLayout([1])).toBeNull();
  });

  it("Reset layout clears a screen's key and its tables' keys and tells the listeners", () => {
    writeLayout("tasks", { left: 400 });
    writeLayout("tasks.list", { w: { id: 90 } });
    writeLayout("facts.list", { w: { state: 90 } });
    const heard: string[][] = [];
    const off = onLayoutReset((keys) => heard.push([...keys]));
    resetScreenLayout("tasks");
    off();
    expect(localStorage.getItem(`${layoutPrefix}tasks`)).toBeNull();
    expect(localStorage.getItem(`${layoutPrefix}tasks.list`)).toBeNull();
    expect(localStorage.getItem(`${layoutPrefix}facts.list`)).not.toBeNull();
    expect(heard).toEqual([["tasks", "tasks.list", "tasks.board"]]);
    expect(screenOfPlace("tasks")).toBe("tasks");
    expect(screenOfPlace("settings")).toBeNull();
  });

  it("Reset layout of Atlas forgets its minimap like Graph's", () => {
    writeLayout("atlas.minimap", true);
    writeLayout("graph.minimap", true);
    resetScreenLayout("atlas");
    expect(localStorage.getItem(`${layoutPrefix}atlas.minimap`)).toBeNull();
    expect(localStorage.getItem(`${layoutPrefix}graph.minimap`)).not.toBeNull();
  });

  it("leading locked columns keep their place whatever the stored order says", () => {
    const withLock = [{ key: "id", locked: true }, { key: "a" }, { key: "b" }];
    expect(orderByLayout(withLock, ["b", "id", "a"]).map((c) => c.key)).toEqual(["id", "b", "a"]);
  });

  it("the stored order ignores columns that no longer exist; a new column keeps its default place", () => {
    expect(orderByLayout(cols("a", "b", "c"), ["c", "gone", "a", "b"]).map((c) => c.key)).toEqual(["c", "a", "b"]);
    // "n" is new: it stays right after "a", the column it follows by default.
    expect(orderByLayout(cols("a", "n", "b", "c"), ["c", "a", "b"]).map((c) => c.key)).toEqual(["c", "a", "n", "b"]);
    expect(orderByLayout(cols("a", "b"), ["gone"]).map((c) => c.key)).toEqual(["a", "b"]);
    expect(orderByLayout(cols("a", "b"), []).map((c) => c.key)).toEqual(["a", "b"]);
  });

  it("moveKey places a key before or after another", () => {
    expect(moveKey(["a", "b", "c"], "c", "a", "before")).toEqual(["c", "a", "b"]);
    expect(moveKey(["a", "b", "c"], "a", "c", "after")).toEqual(["b", "c", "a"]);
    expect(moveKey(["a", "b", "c"], "a", "a", "after")).toEqual(["a", "b", "c"]);
    expect(moveKey(["a", "b"], "a", "gone", "after")).toEqual(["a", "b"]);
  });
});

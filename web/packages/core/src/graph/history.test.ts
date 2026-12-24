import { describe, expect, it } from "vitest";
import { backFocus, focusHistoryCap, pushFocus } from "./history";

describe("focus history", () => {
  it("push, back, back past the start -> null", () => {
    let h = pushFocus([], "task:a");
    h = pushFocus(h, "task:b");
    h = pushFocus(h, "task:b"); // the current focus: no-op
    h = pushFocus(h, "fact:c");
    expect(h).toEqual(["task:a", "task:b", "fact:c"]);
    let r = backFocus(h);
    expect(r).toEqual({ history: ["task:a", "task:b"], focus: "task:b" });
    r = backFocus(r.history);
    expect(r).toEqual({ history: ["task:a"], focus: "task:a" });
    r = backFocus(r.history);
    expect(r).toEqual({ history: [], focus: null });
    expect(backFocus([])).toEqual({ history: [], focus: null });
    // a focus visited before is pushed again, not moved
    expect(pushFocus(["task:a", "task:b"], "task:a")).toEqual(["task:a", "task:b", "task:a"]);
  });

  it("cap 50", () => {
    expect(focusHistoryCap).toBe(50);
    let h: string[] = [];
    for (let i = 0; i < 60; i++) h = pushFocus(h, `task:${i}`);
    expect(h).toHaveLength(50);
    expect(h[0]).toBe("task:10");
    expect(h[49]).toBe("task:59");
    const input = [...h];
    pushFocus(input, "task:x");
    expect(input).toEqual(h); // never mutates its input
  });
});

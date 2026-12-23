import { describe, expect, it } from "vitest";
import { primaryDirectory, switchBlocked, switchedLine, type DirRow } from "./directories";

const row = (id: string, o: Partial<DirRow> = {}): DirRow => ({ id, state: "SHADOW", work: false, configOrder: 0, identical: true, differing: 0, name: id, ...o });

describe("directories", () => {
  it("personal before work, then config order; only a ready row", () =>
    expect(primaryDirectory([row("w", { work: true, configOrder: 0 }), row("p2", { configOrder: 2 }), row("p1", { configOrder: 1, identical: false, differing: 1 })])).toBe("p2"));
  it("a work row when no personal one is ready", () => expect(primaryDirectory([row("p", { state: "SWITCHED" }), row("w2", { work: true, configOrder: 2 }), row("w1", { work: true, configOrder: 1 })])).toBe("w1"));
  it("no primary while one is switching, or nothing compared identical", () => {
    expect(primaryDirectory([row("a"), row("b", { state: "SWITCHING" })])).toBeNull();
    expect(primaryDirectory([row("a", { identical: null }), row("b", { state: "NOT_IMPORTED" })])).toBeNull();
    expect(primaryDirectory([])).toBeNull();
  });
  it("a differing comparison blocks with the sentence", () => expect(switchBlocked(row("p", { identical: false, differing: 1 }), [])).toBe("1 file differs from the original: open the diff and import the file again first"));
  it("several differing files", () => expect(switchBlocked(row("p", { identical: false, differing: 3 }), [])).toBe("3 files differ from the original: open the diff and import the files again first"));
  it("one at a time", () => expect(switchBlocked(row("p"), [row("g", { state: "SWITCHING", name: "Global" })])).toBe("One directory at a time: Global is being switched"));
  it("not blocked: identical or not compared yet, the switching row itself", () => {
    expect(switchBlocked(row("p"), [row("p"), row("q", { state: "SWITCHED" })])).toBeNull();
    expect(switchBlocked(row("p", { identical: null }), [])).toBeNull();
    const s = row("s", { state: "SWITCHING" });
    expect(switchBlocked(s, [s])).toBeNull();
  });
  it("the review's line", () => expect(switchedLine([row("a", { state: "SWITCHED" }), row("b"), row("c"), row("d", { state: "SWITCHED" })])).toBe("2 of 4 directories switched"));
});

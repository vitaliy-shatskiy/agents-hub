import { describe, expect, it } from "vitest";
import { lineMarks, unifiedDiff } from "./lineDiff";

describe("lineDiff", () => {
  it("unifiedDiff keeps shared lines, marks removed lines of the first text and added lines of the second", () => {
    expect(unifiedDiff("a\nb\nc", "a\nx\nc")).toEqual([{ text: "a" }, { text: "b", mark: "removed" }, { text: "x", mark: "added" }, { text: "c" }]);
  });

  it("unifiedDiff of equal texts has no marks; of an empty text it is all added", () => {
    expect(unifiedDiff("a\nb", "a\nb").every((l) => l.mark === undefined)).toBe(true);
    expect(unifiedDiff("", "a")).toEqual([
      { text: "", mark: "removed" },
      { text: "a", mark: "added" },
    ]);
  });

  it("lineMarks numbers the lines each side does not share, from 1", () => {
    expect(lineMarks("a\nb\nc", "a\nx\nc\nd")).toEqual([{ 2: "changed" }, { 2: "changed", 4: "changed" }]);
    expect(lineMarks("same", "same")).toEqual([{}, {}]);
  });
});

import { describe, expect, it } from "vitest";
import { byCodeUnit, collinearOverlap, inside, intersects, segmentEntersBox, simplify, transpose } from "./geometry";

const b = { x: 10, y: 10, w: 20, h: 10 };

describe("geometry", () => {
  it("touching boxes do not intersect; overlapping ones do", () => {
    expect(intersects(b, { x: 30, y: 10, w: 5, h: 5 })).toBe(false);
    expect(intersects(b, { x: 10, y: 20, w: 5, h: 5 })).toBe(false);
    expect(intersects(b, { x: 29, y: 19, w: 5, h: 5 })).toBe(true);
  });
  it("inside", () => {
    expect(inside({ x: 10, y: 10, w: 20, h: 10 }, b)).toBe(true);
    expect(inside({ x: 11, y: 10, w: 20, h: 10 }, b)).toBe(false);
  });
  it("a segment enters a box only through its interior", () => {
    expect(segmentEntersBox([0, 15], [10, 15], b)).toBe(false);
    expect(segmentEntersBox([0, 15], [11, 15], b)).toBe(true);
    expect(segmentEntersBox([0, 10], [50, 10], b)).toBe(false);
    expect(segmentEntersBox([20, 0], [20, 50], b)).toBe(true);
    expect(segmentEntersBox([30, 0], [30, 50], b)).toBe(false);
    expect(() => segmentEntersBox([0, 0], [1, 1], b)).toThrow(RangeError);
  });
  it("collinear overlap is the shared length", () => {
    expect(collinearOverlap([0, 5], [10, 5], [5, 5], [20, 5])).toBe(5);
    expect(collinearOverlap([0, 5], [10, 5], [10, 5], [20, 5])).toBe(0);
    expect(collinearOverlap([0, 5], [10, 5], [5, 6], [20, 6])).toBe(0);
    expect(collinearOverlap([3, 0], [3, 10], [3, 20], [3, 4])).toBe(6);
    expect(collinearOverlap([0, 5], [10, 5], [5, 0], [5, 10])).toBe(0);
  });
  it("transpose swaps the axes", () => {
    expect(transpose(b)).toEqual({ x: 10, y: 10, w: 10, h: 20 });
    expect(transpose([1, 2] as const)).toEqual([2, 1]);
  });
  it("byCodeUnit orders by UTF-16 code unit", () => expect(["alpha", "Zeta", "é", "z"].sort(byCodeUnit)).toEqual(["Zeta", "alpha", "z", "é"]));
  it("simplify drops repeats and straight middles", () =>
    expect(
      simplify([
        [0, 0],
        [0, 0],
        [5, 0],
        [10, 0],
        [10, 5],
        [10, 9],
      ]),
    ).toEqual([
      [0, 0],
      [10, 0],
      [10, 9],
    ]));
});

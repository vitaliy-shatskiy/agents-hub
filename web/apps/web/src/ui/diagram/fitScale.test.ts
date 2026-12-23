import { describe, expect, it } from "vitest";
import { fitScale, fitScaleMin } from "./fitScale";

describe("fitScale", () => {
  it("a picture that fits keeps its size; a wider or taller one scales to the canvas", () => {
    expect(fitScale({ width: 800, height: 400 }, { width: 1218, height: 650 })).toBe(1);
    // 10 directories lay out 1240 px wide on a 1218 px canvas.
    expect(fitScale({ width: 1240, height: 300 }, { width: 1218, height: 650 })).toBeCloseTo(1218 / 1240, 6);
    expect(fitScale({ width: 600, height: 700 }, { width: 1218, height: 650 })).toBeCloseTo(650 / 700, 6);
  });
  it("below the legible minimum it does not scale: null, the picture opens at its own size", () => {
    expect(fitScaleMin).toBe(0.8);
    expect(fitScale({ width: 1218 / 0.8, height: 300 }, { width: 1218, height: 650 })).toBeCloseTo(0.8, 6);
    expect(fitScale({ width: 1218 / 0.79, height: 300 }, { width: 1218, height: 650 })).toBeNull();
  });
  it("a caller may take a smaller least scale: a picture asked for whole is never refused", () => {
    expect(fitScale({ width: 1000, height: 300 }, { width: 250, height: 650 }, 0)).toBeCloseTo(0.25, 6);
  });
  it("a canvas not laid out yet scales nothing", () => {
    expect(fitScale({ width: 5000, height: 300 }, { width: 0, height: 0 })).toBe(1);
  });
});

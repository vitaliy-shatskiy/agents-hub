import { describe, expect, it } from "vitest";
import { fromGql, liveStatuses, statusOrder, toGql, type DisplayStatus } from "./vocab";

describe("vocab", () => {
  it("toGql and fromGql round-trip all eight statuses", () => {
    expect(statusOrder).toHaveLength(8);
    for (const s of statusOrder) expect(fromGql(toGql(s))).toBe(s);
  });

  it("in_progress is IN_PROGRESS", () => {
    expect(toGql("in_progress")).toBe("IN_PROGRESS");
    expect(fromGql("IN_PROGRESS")).toBe("in_progress");
  });

  it("a value outside the eight throws", () => {
    expect(() => fromGql("NOPE")).toThrow();
    expect(() => fromGql("open")).toThrow();
  });

  it("the order runs from open to dropped; live statuses are all but done and dropped", () => {
    const order: DisplayStatus[] = ["open", "in_progress", "blocked", "waiting", "deferred", "watch", "done", "dropped"];
    expect(statusOrder).toEqual(order);
    expect(liveStatuses).toEqual(order.slice(0, 6));
  });
});

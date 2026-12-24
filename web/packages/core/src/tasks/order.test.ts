import { describe, expect, it } from "vitest";
import { compareTasks, type Sortable } from "./order";

const at = (m: number) => new Date(Date.UTC(2026, 9, 9, 12, m)).toISOString();
const row = (rowId: number, o: Partial<Sortable> = {}): Sortable => ({
  projectKey: "DM",
  number: rowId,
  priority: "P2",
  updatedAt: at(0),
  createdAt: at(0),
  rowId,
  ...o,
});
const ids = (rows: Sortable[], order: Parameters<typeof compareTasks>[0]) => [...rows].sort(compareTasks(order)).map((r) => r.rowId);

describe("compareTasks", () => {
  it("number: project key ordinal, then number, then id", () => {
    const rows = [row(1, { projectKey: "DM", number: 7 }), row(2, { projectKey: "AG", number: 7 }), row(3, { projectKey: "DM", number: 2 }), row(4, { projectKey: "ag", number: 1 })];
    expect(ids(rows, "number")).toEqual([2, 3, 1, 4]); // "AG" < "DM" < "ag" (ordinal)
  });

  it("number: two projects with equal numbers never tie", () => {
    const rows = [row(10, { projectKey: "DM", number: 5 }), row(11, { projectKey: "AG", number: 5 })];
    expect(ids(rows, "number")).toEqual([11, 10]);
    expect(compareTasks("number")(rows[0]!, rows[1]!)).not.toBe(0);
  });

  it("updated: newest first, equal updatedAt by id descending", () => {
    const rows = [row(1, { updatedAt: at(1) }), row(2, { updatedAt: at(5) }), row(3, { updatedAt: at(1) }), row(4, { updatedAt: at(1) })];
    expect(ids(rows, "updated")).toEqual([2, 4, 3, 1]);
  });

  it("priority: P0 first, then updated desc, then id desc", () => {
    const rows = [row(1, { priority: "P2", updatedAt: at(9) }), row(2, { priority: "P0", updatedAt: at(1) }), row(3, { priority: "P2", updatedAt: at(1) }), row(4, { priority: "P2", updatedAt: at(1) })];
    expect(ids(rows, "priority")).toEqual([2, 1, 4, 3]);
  });

  it("newest: createdAt desc, equal by id desc", () => {
    const rows = [row(1, { createdAt: at(3) }), row(2, { createdAt: at(1) }), row(3, { createdAt: at(3) })];
    expect(ids(rows, "newest")).toEqual([3, 1, 2]);
  });

  it("times compare as instants, not as text", () => {
    const a = row(1, { updatedAt: "2026-10-09T12:00:00.000+03:00" }); // 09:00Z
    const b = row(2, { updatedAt: "2026-10-09T10:00:00.000Z" });
    expect(ids([a, b], "updated")).toEqual([2, 1]);
  });

  it("every order is total: only the same row compares equal", () => {
    const rows = [row(1), row(2, { projectKey: "AG", number: 1 }), row(3)];
    for (const order of ["number", "updated", "priority", "newest"] as const) {
      const cmp = compareTasks(order);
      for (const a of rows) for (const b of rows) expect(cmp(a, b) === 0).toBe(a === b);
    }
  });
});

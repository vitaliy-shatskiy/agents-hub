import { describe, expect, it } from "vitest";
import { appendPage, mergeChanged, newCount, shownCount, type Changed, type LiveState } from "./live";
import type { Sortable } from "./order";

const at = (m: number) => new Date(Date.UTC(2026, 9, 9, 12, m)).toISOString();
const sort = (rowId: number, minute: number): Sortable => ({
  projectKey: "DM",
  number: rowId,
  priority: "P2",
  updatedAt: at(minute),
  createdAt: at(0),
  rowId,
});
// Sorted by "updated": a (minute 30) above b (minute 20) above c (minute 10).
const sa = sort(1, 30);
const sb = sort(2, 20);
const sc = sort(3, 10);

const state = (o: Partial<LiveState> = {}): LiveState => ({
  rows: [
    { id: "a", sort: sa },
    { id: "b", sort: sb },
    { id: "c", sort: sc },
  ],
  endReached: true,
  pulse: {},
  left: [],
  newIds: [],
  ...o,
});
const top = { order: "updated" as const, atTop: true, now: 1000 };
const ids = (s: LiveState) => s.rows.map((r) => r.id);

describe("live", () => {
  it("shown excludes left rows", () => {
    const s = {
      rows: [
        { id: "a", sort: sa },
        { id: "b", sort: sb },
      ],
      endReached: true,
      pulse: {},
      left: [],
      newIds: [],
    };
    const next = mergeChanged(s, [{ id: "b", sort: sb, matches: false }], { order: "updated", atTop: true, now: 0 });
    expect(next.rows).toHaveLength(2);
    expect(shownCount(next)).toBe(1);
  });

  it("a loaded row that still matches: pulse, position unchanged", () => {
    const next = mergeChanged(state(), [{ id: "c", sort: sort(3, 59), matches: true }], top);
    expect(ids(next)).toEqual(["a", "b", "c"]);
    expect(next.pulse).toEqual({ c: 1000 });
    expect(next.left).toEqual([]);
    expect(shownCount(next)).toBe(3);
  });

  it("a loaded row that no longer matches: pulse and left, kept in place, not shown", () => {
    const next = mergeChanged(state(), [{ id: "b", sort: sort(2, 59), matches: false }], top);
    expect(ids(next)).toEqual(["a", "b", "c"]);
    expect(next.pulse).toEqual({ b: 1000 });
    expect(next.left).toEqual(["b"]);
    expect(shownCount(next)).toBe(2);
  });

  it("a left row that matches again leaves left", () => {
    const next = mergeChanged(state({ left: ["b"] }), [{ id: "b", sort: sb, matches: true }], top);
    expect(next.left).toEqual([]);
    expect(next.pulse).toEqual({ b: 1000 });
    expect(shownCount(next)).toBe(3);
  });

  it("a new matching row at the top, inside the loaded rows: inserted at its place with a pulse", () => {
    const next = mergeChanged(state({ endReached: false }), [{ id: "n", sort: sort(9, 25), matches: true }], top);
    expect(ids(next)).toEqual(["a", "n", "b", "c"]);
    expect(next.pulse).toEqual({ n: 1000 });
    expect(next.newIds).toEqual([]);
    expect(shownCount(next)).toBe(4);
  });

  it("a new matching row past the loaded rows: appended at the end of the list, left to paging otherwise", () => {
    const late = { id: "n", sort: sort(9, 5), matches: true };
    expect(ids(mergeChanged(state({ endReached: true }), [late], top))).toEqual(["a", "b", "c", "n"]);
    const paged = mergeChanged(state({ endReached: false }), [late], top);
    expect(ids(paged)).toEqual(["a", "b", "c"]);
    expect(paged.pulse).toEqual({});
    expect(paged.newIds).toEqual([]);
  });

  it("a new matching row while not at the top: newIds, rows unchanged", () => {
    const next = mergeChanged(state(), [{ id: "n", sort: sort(9, 59), matches: true }], { ...top, atTop: false });
    expect(ids(next)).toEqual(["a", "b", "c"]);
    expect(next.newIds).toEqual(["n"]);
    expect(newCount(next)).toBe(1);
    expect(shownCount(next)).toBe(3);
  });

  it("a waiting new row that stops matching leaves the pill", () => {
    const next = mergeChanged(state({ newIds: ["n"] }), [{ id: "n", sort: sort(9, 59), matches: false }], { ...top, atTop: false });
    expect(next.newIds).toEqual([]);
  });

  it("a waiting new row whose place moves past the loaded rows leaves the pill", () => {
    const next = mergeChanged(state({ endReached: false, newIds: ["n"] }), [{ id: "n", sort: sort(9, 5), matches: true }], { ...top, atTop: false });
    expect(next.newIds).toEqual([]);
    expect(newCount(next)).toBe(0);
    expect(ids(next)).toEqual(["a", "b", "c"]);
  });

  it("a page that loads a waiting new row takes it out of the pill", () => {
    const s = state({ endReached: false, newIds: ["n", "m"] });
    const next = appendPage(
      s,
      [
        { id: "c", sort: sc },
        { id: "n", sort: sort(9, 5) },
      ],
      true,
    );
    expect(ids(next)).toEqual(["a", "b", "c", "n"]);
    expect(next.newIds).toEqual(["m"]);
    expect(next.endReached).toBe(true);
    expect(s.newIds).toEqual(["n", "m"]);
  });

  it("a non-matching unloaded row is ignored", () => {
    const s = state();
    const next = mergeChanged(s, [{ id: "x", sort: sort(9, 59), matches: false }], top);
    expect(next).toEqual(s);
  });

  it("the same change twice: one pulse, no duplicate", () => {
    const c: Changed = { id: "n", sort: sort(9, 59), matches: true };
    const once = mergeChanged(state(), [c, c], top);
    const twice = mergeChanged(once, [c], { ...top, now: 2000 });
    expect(ids(once)).toEqual(["n", "a", "b", "c"]);
    expect(ids(twice)).toEqual(["n", "a", "b", "c"]);
    expect(Object.keys(twice.pulse)).toEqual(["n"]);
    const away = { ...top, atTop: false };
    const pill = mergeChanged(mergeChanged(state(), [c, c], away), [c], away);
    expect(pill.newIds).toEqual(["n"]);
    const left = mergeChanged(mergeChanged(state(), [{ id: "b", sort: sb, matches: false }], top), [{ id: "b", sort: sb, matches: false }], top);
    expect(left.left).toEqual(["b"]);
    expect(shownCount(left)).toBe(2);
  });

  it("the last change of a row in one batch wins", () => {
    const next = mergeChanged(
      state(),
      [
        { id: "b", sort: sb, matches: false },
        { id: "b", sort: sb, matches: true },
      ],
      top,
    );
    expect(next.left).toEqual([]);
  });

  it("an empty list that reached its end takes a new row", () => {
    const next = mergeChanged(state({ rows: [] }), [{ id: "n", sort: sort(9, 1), matches: true }], top);
    expect(ids(next)).toEqual(["n"]);
  });

  it("the state passed in is never changed", () => {
    const s = state();
    const copy = structuredClone(s);
    mergeChanged(
      s,
      [
        { id: "b", sort: sb, matches: false },
        { id: "n", sort: sort(9, 59), matches: true },
      ],
      top,
    );
    expect(s).toEqual(copy);
  });
});

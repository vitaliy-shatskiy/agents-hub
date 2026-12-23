import { describe, expect, it } from "vitest";
import { factsFooter } from "./footer";
import { appendFactsPage, compareFactRows, emptyFactsList, mergeChangedFacts, shownFactsCount, type ChangedFact, type FactsListState, type LiveFactRow } from "./live";
import type { FactGroup } from "./vocab";

/** A fresh own row; `n` = row id, newer `n` = newer `updatedAt`, so in stale-first order a higher `n` comes first. */
const r = (id: string, n: number, o: { group?: FactGroup; stale?: boolean; ordinal?: number } = {}): LiveFactRow => ({
  id,
  group: o.group ?? "own",
  orderKey: { stale: o.stale ?? false, updatedAt: new Date(Date.UTC(2026, 9, 1, 0, n)).toISOString(), rowId: n, ordinal: o.ordinal ?? n },
});
const ch = (row: LiveFactRow, matches: boolean, supersededBy?: string): ChangedFact => ({ ...row, matches, supersededBy });
const ids = (s: FactsListState) => s.rows.map((x) => x.id);
const top = { order: "stale-first" as const, atTop: true };
const away = { order: "stale-first" as const, atTop: false };

// loaded: c(30) b(20) a(10), newest first
const abc = () => emptyFactsList([r("c", 30), r("b", 20), r("a", 10)]);

describe("mergeChangedFacts", () => {
  it("a loaded row that still matches pulses in place", () => {
    const s = mergeChangedFacts(abc(), [ch(r("b", 99), true)], top);
    expect(ids(s)).toEqual(["c", "b", "a"]);
    expect([...s.pulsed]).toEqual(["b"]);
    expect(s.left.size).toBe(0);
    expect(s.newCount).toBe(0);
  });

  it("a loaded row that no longer matches pulses and stays as left, uncounted", () => {
    const s = mergeChangedFacts(abc(), [ch(r("b", 20), false)], top);
    expect(ids(s)).toEqual(["c", "b", "a"]);
    expect([...s.pulsed]).toEqual(["b"]);
    expect([...s.left]).toEqual(["b"]);
    expect(shownFactsCount(s)).toBe(2);
    expect(s.newCount).toBe(0);
  });

  it("a left row that matches again is counted again", () => {
    const s = mergeChangedFacts({ ...abc(), left: new Set(["b"]) }, [ch(r("b", 20), true)], top);
    expect(s.left.size).toBe(0);
    expect(shownFactsCount(s)).toBe(3);
  });

  it("a superseded row is replaced in place by a matching successor, which pulses", () => {
    const s = mergeChangedFacts(abc(), [ch(r("b", 20), false, "d"), ch(r("d", 40), true)], top);
    expect(ids(s)).toEqual(["c", "d", "a"]);
    expect([...s.pulsed]).toEqual(["d"]);
    expect(s.left.size).toBe(0);
    expect(s.newCount).toBe(0);
    expect(shownFactsCount(s)).toBe(3);
  });

  it("the successor listed first in the batch is still placed in place, not inserted", () => {
    const s = mergeChangedFacts(abc(), [ch(r("d", 40), true), ch(r("b", 20), false, "d")], top);
    expect(ids(s)).toEqual(["c", "d", "a"]);
    expect(s.newCount).toBe(0);
  });

  it("a supersede split over two batches pairs: the old row is replaced, the successor is not new", () => {
    const one = mergeChangedFacts(abc(), [ch(r("b", 20), false, "d")], away);
    expect([...one.left]).toEqual(["b"]);
    const two = mergeChangedFacts(one, [ch(r("d", 40), true)], away);
    expect(ids(two)).toEqual(["c", "d", "a"]);
    expect(two.left.size).toBe(0);
    expect(two.newCount).toBe(0);
    expect(two.successors.size).toBe(0);
  });

  it("the successor first, pending, then the supersede: replaced in place, the pill drops it", () => {
    const one = mergeChangedFacts(abc(), [ch(r("d", 25), true)], away);
    expect(one.newCount).toBe(1);
    const two = mergeChangedFacts(one, [ch(r("b", 20), false, "d")], away);
    expect(ids(two)).toEqual(["c", "d", "a"]);
    expect(two.newCount).toBe(0);
  });

  it("a successor that does not match leaves the old row as left", () => {
    const s = mergeChangedFacts(abc(), [ch(r("b", 20), false, "d"), ch(r("d", 40), false)], top);
    expect(ids(s)).toEqual(["c", "b", "a"]);
    expect([...s.left]).toEqual(["b"]);
    expect(s.newCount).toBe(0);
  });

  it("a successor already loaded is not placed twice", () => {
    const s = mergeChangedFacts(abc(), [ch(r("a", 10), false, "c"), ch(r("c", 30), true)], top);
    expect(ids(s)).toEqual(["c", "b", "a"]);
    expect([...s.left]).toEqual(["a"]);
  });

  it("a new matching row inside the loaded rows goes in at its place when at the top", () => {
    const s = mergeChangedFacts(abc(), [ch(r("x", 25), true), ch(r("y", 26), false)], top);
    expect(ids(s)).toEqual(["c", "x", "b", "a"]);
    expect([...s.pulsed]).toEqual(["x"]);
    expect(s.newCount).toBe(0);
  });

  it("a new matching row counts as new while scrolled away, the rows unchanged", () => {
    const s = mergeChangedFacts(abc(), [ch(r("x", 25), true), ch(r("y", 26), false)], away);
    expect(ids(s)).toEqual(["c", "b", "a"]);
    expect(s.newCount).toBe(1);
    expect(s.pulsed.size).toBe(0);
  });

  it("a stale fact sorts before fresh ones; another group after the own rows", () => {
    const s = mergeChangedFacts(abc(), [ch(r("s", 1, { stale: true }), true), ch(r("o", 99, { group: "organisation" }), true)], { ...top });
    expect(ids(s)).toEqual(["s", "c", "b", "a"]); // "o" sorts past the loaded rows: paging brings it
    expect(s.newCount).toBe(0);
  });

  it("a place past the loaded rows is left to paging, and a pending id whose place moved there leaves the pill", () => {
    const one = mergeChangedFacts(abc(), [ch(r("x", 25), true)], away);
    expect(one.newCount).toBe(1);
    const two = mergeChangedFacts(one, [ch(r("x", 5), true)], away);
    expect(two.newCount).toBe(0);
    expect(ids(two)).toEqual(["c", "b", "a"]);
  });

  it("past the loaded rows with the end reached: appended", () => {
    const s = mergeChangedFacts(emptyFactsList([r("c", 30)], true), [ch(r("x", 5), true)], top);
    expect(ids(s)).toEqual(["c", "x"]);
  });

  it("card order places by ordinal", () => {
    const s = mergeChangedFacts(emptyFactsList([r("a", 1, { ordinal: 1 }), r("c", 3, { ordinal: 3 })], true), [ch(r("b", 9, { ordinal: 2 }), true)], { order: "card-order", atTop: true });
    expect(ids(s)).toEqual(["a", "b", "c"]);
  });

  it("the same change twice is one pulse and one new", () => {
    const once = mergeChangedFacts(abc(), [ch(r("a", 10), true), ch(r("a", 10), true), ch(r("x", 25), true), ch(r("x", 25), true)], away);
    expect(once.pulsed.size).toBe(1);
    expect(once.newCount).toBe(1);
    const twice = mergeChangedFacts(once, [ch(r("a", 10), true), ch(r("x", 25), true)], away);
    expect(twice.pulsed.size).toBe(1);
    expect(twice.newCount).toBe(1);
  });

  it("a pending row that stops matching leaves the count", () => {
    const one = mergeChangedFacts(abc(), [ch(r("x", 25), true)], away);
    expect(mergeChangedFacts(one, [ch(r("x", 25), false)], away).newCount).toBe(0);
  });

  it("the state passed in is not changed", () => {
    const s = abc();
    mergeChangedFacts(s, [ch(r("a", 10), false), ch(r("b", 20), false, "z"), ch(r("q", 25), true), ch(r("w", 26), true)], away);
    expect(s).toEqual(abc());
  });
});

describe("appendFactsPage", () => {
  it("appends without duplicates, takes the page's end, drops paged ids from the pill", () => {
    const one = mergeChangedFacts(abc(), [ch(r("x", 15), true)], away);
    expect(one.newCount).toBe(1);
    const s = appendFactsPage(one, [r("a", 10), r("x", 15), r("z", 5)], true);
    expect(ids(s)).toEqual(["c", "b", "a", "x", "z"]);
    expect(s.endReached).toBe(true);
    expect(s.newCount).toBe(0);
  });
  it("a paged successor ends the wait of its left row", () => {
    const one = mergeChangedFacts(abc(), [ch(r("b", 20), false, "d")], away);
    const s = appendFactsPage(one, [r("d", 5)], false);
    expect(s.successors.size).toBe(0);
    expect([...s.left]).toEqual(["b"]);
  });
});

describe("compareFactRows", () => {
  const at = (id: string, updatedAt: string): LiveFactRow => ({ id, group: "own", orderKey: { stale: false, updatedAt, rowId: 1, ordinal: 0 } });
  it("two rows 0.1 ms apart: the newer first, as the server orders them", () => {
    const cmp = compareFactRows("stale-first");
    expect(cmp(at("new", "2026-10-01T00:00:00.0002Z"), at("old", "2026-10-01T00:00:00.0001Z"))).toBeLessThan(0);
    expect(cmp(at("old", "2026-10-01T00:00:00.0001Z"), at("new", "2026-10-01T00:00:00.0002Z"))).toBeGreaterThan(0);
  });
  it("the same instant in another offset is equal on time (the row id decides)", () => expect(compareFactRows("stale-first")(at("a", "2026-10-01T03:00:00.0001+03:00"), at("b", "2026-10-01T00:00:00.0001000Z"))).toBe(0));
});

describe("shown count per group", () => {
  it("a loaded row takes the group a change reports, in place", () => {
    const s = mergeChangedFacts(abc(), [ch(r("b", 20, { group: "organisation" }), true)], top);
    expect(ids(s)).toEqual(["c", "b", "a"]);
    expect(shownFactsCount(s)).toBe(2);
    expect(shownFactsCount(s, "organisation")).toBe(1);
    expect(s.rows[1]!.group).toBe("organisation");
  });

  it("6 own + 4 organisation + 13 personal loaded, one own row left: the footer reads 5 of 6", () => {
    const rows = [
      ...Array.from({ length: 6 }, (_, i) => r(`o${i}`, 100 - i)),
      ...Array.from({ length: 4 }, (_, i) => r(`g${i}`, 50 - i, { group: "organisation" })),
      ...Array.from({ length: 13 }, (_, i) => r(`p${i}`, 30 - i, { group: "personal" })),
    ];
    const s = mergeChangedFacts(emptyFactsList(rows, true), [ch(r("o2", 98), false)], top);
    expect(shownFactsCount(s)).toBe(5);
    expect(shownFactsCount(s, "personal")).toBe(13);
    expect(factsFooter({ shown: shownFactsCount(s), byGroup: { own: 6, organisation: 4, personal: 13 }, scope: "Orbit API", more: false })).toBe("5 of 6 facts · 4 organisation · 13 personal shown here · Orbit API");
  });
});

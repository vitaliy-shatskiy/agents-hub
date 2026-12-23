import { describe, expect, it } from "vitest";
import { checkRow, viewsOf, withChecks } from "./generationChecks";
import type { AtlasCheckRow, AtlasGenerationRow } from "./types";

const gen = (id: string, by: string, at: string, orgs: readonly number[] = [1, 2]): AtlasGenerationRow => ({ id, at, by, slots: 0, added: 0, removed: 0, dropped: 0, attrsChanged: 0, problems: 0, notes: 0, counted: true, views: [], orgs });
const check = (at: string, view: AtlasCheckRow["view"], outcome: AtlasCheckRow["outcome"], sourcesChanged = 0, reason: string | null = null, orgId = 1): AtlasCheckRow => ({ at, view, outcome, sourcesChanged, reason, orgId });

describe("withChecks (the Activity's source checks)", () => {
  it("gives each push the newest check run after it and before the next push, merged per view; a refresh row gets none", () => {
    const rows = [gen("p2", "push", "2026-11-19T12:00:00Z"), gen("r1", "refresh", "2026-11-19T11:30:00Z"), gen("p1", "push", "2026-11-19T11:00:00Z")];
    const checks = [
      check("2026-11-19T12:20:00Z", "landscape", "changed", 2),
      check("2026-11-19T12:20:00Z", "landscape", "unchanged", 0, null, 2),
      check("2026-11-19T12:20:00Z", "hooks", "unchanged"),
      check("2026-11-19T12:20:00Z", "hooks", "not-run", 0, "no push of this organisation to check against", 2),
      check("2026-11-19T12:10:00Z", "landscape", "unchanged"),
      check("2026-11-19T11:10:00Z", "deployment", "not-run", 0, "read failed"),
    ];

    const out = withChecks(rows, checks);

    expect(out.map((g) => g.checks ?? null)).toEqual([
      [
        { view: "landscape", outcome: "changed", sourcesChanged: 2, reason: null },
        { view: "hooks", outcome: "not-run", sourcesChanged: 0, reason: "no push of this organisation to check against" },
      ],
      null,
      [{ view: "deployment", outcome: "not-run", sourcesChanged: 0, reason: "read failed" }],
    ]);
  });

  it("reads the wire: views by the site's ids, an outcome the site does not know as not run with the outcome as its reason", () => {
    expect(viewsOf(["LANDSCAPE", "DATA_MODEL", "SOMETHING_NEW"])).toEqual(["landscape", "data-model"]);
    expect(checkRow({ at: "2026-11-19T12:00:00Z", view: "HOOKS", outcome: "skipped", sourcesChanged: 0, reason: null, orgId: 7 })).toEqual([
      { at: "2026-11-19T12:00:00Z", view: "hooks", outcome: "not-run", sourcesChanged: 0, reason: "skipped", orgId: 7 },
    ]);
    expect(checkRow({ at: "2026-11-19T12:00:00Z", view: "SOMETHING_NEW", outcome: "unchanged", sourcesChanged: 0, reason: null, orgId: 7 })).toEqual([]);
  });

  it("a push with no check read for it carries none (nothing said, never a pass)", () => {
    const rows = [gen("p1", "push", "2026-11-19T12:00:00Z")];

    const out = withChecks(rows, [check("2026-11-19T11:59:00Z", "landscape", "unchanged")]);

    expect(out[0]).toEqual(rows[0]);
    expect(out[0]?.checks).toBeUndefined();
  });

  it("a run cut at the page edge (more checks past the page) is never said: the previous push says nothing rather than a part of its run", () => {
    // The page holds the whole 12:10 run but only organisation 1's row of the 11:10 run: organisation 2's check fell
    // past the page.
    const rows = [gen("p2", "push", "2026-11-19T12:00:00Z"), gen("p1", "push", "2026-11-19T11:00:00Z")];
    const checks = [check("2026-11-19T12:10:00Z", "landscape", "unchanged", 0, null, 1), check("2026-11-19T12:10:00Z", "landscape", "unchanged", 0, null, 2), check("2026-11-19T11:10:00Z", "hooks", "unchanged", 0, null, 1)];

    const out = withChecks(rows, checks, true);

    expect(out.map((g) => g.checks ?? null)).toEqual([[{ view: "landscape", outcome: "unchanged", sourcesChanged: 0, reason: null }], null]);
  });

  it("a page holding a single run that is itself cut says nothing at all; a page with no more rows keeps its oldest run", () => {
    const rows = [gen("p1", "push", "2026-11-19T11:00:00Z")];
    const checks = [check("2026-11-19T11:10:00Z", "hooks", "unchanged", 0, null, 1)];

    expect(withChecks(rows, checks, true)[0]?.checks).toBeUndefined();
    expect(withChecks(rows, checks, false)[0]?.checks).toEqual([{ view: "hooks", outcome: "unchanged", sourcesChanged: 0, reason: null }]);
  });

  it("gives each organisation's checks to the newest push that counted for that organisation, never to a newer push of another", () => {
    // pA counted organisation 1 only, pB organisation 2 only; one 12:10 run checked both.
    const rows = [gen("pA", "push", "2026-11-19T12:00:00Z", [1]), gen("r", "refresh", "2026-11-19T11:30:00Z", []), gen("pB", "push", "2026-11-19T11:00:00Z", [2])];
    const checks = [check("2026-11-19T12:10:00Z", "landscape", "changed", 3, null, 1), check("2026-11-19T12:10:00Z", "landscape", "not-run", 0, "read failed", 2)];

    const out = withChecks(rows, checks);

    expect(out.map((g) => g.checks ?? null)).toEqual([[{ view: "landscape", outcome: "changed", sourcesChanged: 3, reason: null }], null, [{ view: "landscape", outcome: "not-run", sourcesChanged: 0, reason: "read failed" }]]);
  });

  it("a push that counted no organisation gets no check and takes none from the push the check was against", () => {
    const rows = [gen("p0", "push", "2026-11-19T12:00:00Z", []), gen("p1", "push", "2026-11-19T11:00:00Z", [1])];

    const out = withChecks(rows, [check("2026-11-19T12:10:00Z", "hooks", "unchanged", 0, null, 1)]);

    expect(out.map((g) => g.checks ?? null)).toEqual([null, [{ view: "hooks", outcome: "unchanged", sourcesChanged: 0, reason: null }]]);
  });
});

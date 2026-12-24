import { describe, expect, it } from "vitest";
import { defaultFactsFilter, factsUrl, parseFactsUrl, toFactFilterInput, type FactsUrl } from "./filter";

describe("facts URL", () => {
  it("round-trips every field", () => {
    const u = { ...parseFactsUrl(""), selected: "F-311", view: "file" as const, filter: { ...defaultFactsFilter("DM"), stale: true, text: "a b" } };
    expect(parseFactsUrl(factsUrl(u))).toEqual(u);
  });
  it("round-trips every field set off its default", () => {
    const u: FactsUrl = {
      filter: { scope: { project: null, org: "Acme" }, card: "Q2FyZDox", types: ["user", "reference"], stale: true, needsCheck: true, conflicts: true, fileOwned: true, personal: false, retired: true, text: "x & y=?" },
      selected: "F-9",
      tab: "history",
      view: "facts",
      asof: "2026-10-08T12:00:00.000Z",
    };
    expect(parseFactsUrl(factsUrl(u))).toEqual(u);
  });
  it("garbage falls back to defaults", () => expect(parseFactsUrl("?stale=maybe&view=x").filter).toEqual(defaultFactsFilter(null)));
  it("defaults write nothing", () => expect(factsUrl(parseFactsUrl(""))).toBe(""));
  it("an unknown type drops the key; a bad date, tab or view is null", () => {
    const u = parseFactsUrl("?type=user&type=bogus&asof=1&tab=Hist%20ory&view=FILE");
    expect(u.filter.types).toEqual([]);
    expect(u).toMatchObject({ asof: null, tab: null, view: null });
  });
  it("an unknown tab falls back to the default", () => {
    expect(parseFactsUrl("?tab=nonsense").tab).toBeNull();
    expect(parseFactsUrl("?tab=history").tab).toBe("history");
  });
  it("asof: a strict instant with an offset, else the default", () => {
    for (const ok of ["2026-10-08T12:00Z", "2026-10-08T12:00:00.000Z", "2026-10-08T12:00:00+03:00", "2024-02-29T00:00:00Z"]) expect(parseFactsUrl(`?asof=${encodeURIComponent(ok)}`).asof, ok).toBe(ok);
    for (const bad of ["2026-10-08", "2026-10-08T12:00", "2026-02-30T00:00Z", "2025-02-29T00:00Z", "2026-13-01T00:00Z", "2026-10-08T24:00Z", "2026-10-08T12:60Z", "2026-10-08T12:00+03:60", "1"])
      expect(parseFactsUrl(`?asof=${encodeURIComponent(bad)}`).asof, bad).toBeNull();
  });
  it("a project and an organisation together keep the project", () => expect(parseFactsUrl("?project=DM&memory=Acme").filter.scope).toEqual({ project: "DM", org: null }));
  it("the organisation scope has its own key: memory=<organisation name>", () => {
    expect(parseFactsUrl("?memory=Acme").filter.scope).toEqual({ project: null, org: "Acme" });
    expect(factsUrl({ ...parseFactsUrl(""), filter: { ...defaultFactsFilter(null), scope: { project: null, org: "Acme" } } })).toBe("?memory=Acme");
  });
  it("the toolbar's org mode is never a scope: org=personal at All projects is the personal scope (D144)", () => {
    expect(parseFactsUrl("?org=personal").filter.scope).toEqual({ project: null, org: null });
    expect(parseFactsUrl("?org=personal").filter).toEqual(defaultFactsFilter(null));
  });
  it("org=work never becomes a scope", () => {
    expect(parseFactsUrl("?org=work").filter.scope).toEqual({ project: null, org: null });
    expect(parseFactsUrl("?project=DM&org=work").filter.scope).toEqual({ project: "DM", org: null });
    expect(factsUrl(parseFactsUrl("?org=work"))).toBe("");
  });
  it("the default filter: personal shown, retired hidden, no chip on", () =>
    expect(defaultFactsFilter("DM")).toEqual({ scope: { project: "DM", org: null }, card: null, types: [], stale: false, needsCheck: false, conflicts: false, fileOwned: false, personal: true, retired: false, text: "" }));
});

describe("toFactFilterInput", () => {
  it("the FactFilterInput shape", () =>
    expect(toFactFilterInput({ ...defaultFactsFilter("DM"), types: ["user", "feedback"], stale: true, retired: true, text: "vpn" })).toEqual({
      scope: { project: "DM" },
      card: null,
      types: ["USER", "FEEDBACK"],
      staleOnly: true,
      needsCheckOnly: false,
      conflictsOnly: false,
      fileOwnedOnly: false,
      personal: true,
      includeRetired: true,
      text: "vpn",
    }));
  it("no scope = personal only; no types or text = null", () => expect(toFactFilterInput(defaultFactsFilter(null))).toMatchObject({ scope: {}, types: null, text: null }));
  it("never both a project and an organisation", () => expect(toFactFilterInput({ ...defaultFactsFilter("DM"), scope: { project: "DM", org: "Acme" } }).scope).toEqual({ project: "DM" }));
  it("an organisation scope", () => expect(toFactFilterInput({ ...defaultFactsFilter(null), scope: { project: null, org: "Acme" } }).scope).toEqual({ org: "Acme" }));
});

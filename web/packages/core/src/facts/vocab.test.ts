import { describe, expect, it } from "vitest";
import { factColumnsFitOrder, freshnessWord, groupOrder } from "./vocab";

describe("facts vocabulary", () => {
  it("a stale fact reads as the agents' word", () => {
    expect(freshnessWord("fresh")).toBe("fresh");
    expect(freshnessWord("check")).toBe("check");
    expect(freshnessWord("retired")).toBe("retired");
  });
  it("groups: own, organisation, personal, everywhere", () => expect(groupOrder).toEqual(["own", "organisation", "personal", "everywhere"]));
  it("columns leave: source, project, card, verified, type", () => expect(factColumnsFitOrder).toEqual(["source", "project", "card", "verified", "type"]));
});

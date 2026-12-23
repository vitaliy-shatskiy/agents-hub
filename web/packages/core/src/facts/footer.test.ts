import { describe, expect, it } from "vitest";
import { factsFooter } from "./footer";

describe("factsFooter", () => {
  it("a work project counts the groups apart", () =>
    expect(factsFooter({ shown: 6, byGroup: { own: 6, organisation: 4, personal: 13 }, scope: "Orbit API", more: false })).toBe("6 of 6 facts · 4 organisation · 13 personal shown here · Orbit API"));
  it("a personal project with everywhere", () => expect(factsFooter({ shown: 18, byGroup: { own: 18, everywhere: 1 }, scope: "SampleApp", more: false })).toBe("18 of 18 facts · 1 everywhere · SampleApp"));
  it("more to load", () => expect(factsFooter({ shown: 100, byGroup: { own: 412 }, scope: "SampleApp", more: true })).toBe("100 of 412 facts · SampleApp · more rows load on scroll"));
  it("never more shown than the own total", () => expect(factsFooter({ shown: 13, byGroup: { own: 12, personal: 3 }, scope: "Orbit API", more: false })).toBe("12 of 12 facts · 3 personal shown here · Orbit API"));
  it("groups in the fixed order, a zero group left out", () =>
    expect(factsFooter({ shown: 2, byGroup: { everywhere: 1, personal: 0, organisation: 3, own: 2 }, scope: "S", more: false, orgName: "Acme" })).toBe("2 of 2 facts · 3 organisation · 1 everywhere · S"));
  it("an empty scope", () => expect(factsFooter({ shown: 0, byGroup: {}, scope: "S", more: false })).toBe("0 of 0 facts · S"));
  // the footer still leads with a facts count
  it("no own fact, rows of another group: it leads with the facts the table holds, never '0 of 0 facts'", () =>
    expect(factsFooter({ shown: 0, byGroup: { own: 0, organisation: 7 }, scope: "LAB1", more: false })).toBe("7 facts · 7 organisation · LAB1"));
  it("no own fact, rows of two other groups: one count of them all leads", () =>
    expect(factsFooter({ shown: 0, byGroup: { own: 0, organisation: 1, personal: 3 }, scope: "S", more: true })).toBe("4 facts · 1 organisation · 3 personal shown here · S · more rows load on scroll"));
});

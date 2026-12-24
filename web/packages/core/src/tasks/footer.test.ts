import { describe, expect, it } from "vitest";
import { footerText } from "./footer";

describe("footer", () => {
  it("more to load", () => expect(footerText({ shown: 100, total: 412, scope: "SampleApp", more: true })).toBe("100 of 412 · SampleApp · more rows load on scroll"));
  it("end of list", () => expect(footerText({ shown: 12, total: 12, scope: "All projects", more: false })).toBe("12 of 12 · All projects"));
  it("never more shown than total", () => expect(footerText({ shown: 13, total: 12, scope: "All projects", more: false })).toBe("12 of 12 · All projects"));
  it("an empty list", () => expect(footerText({ shown: 0, total: 0, scope: "Agents Hub", more: false })).toBe("0 of 0 · Agents Hub"));
  it("the bar's filters and what they hide", () => {
    expect(footerText({ shown: 5, total: 5, scope: "All projects", more: false, filters: 3, hidden: 41 })).toBe("5 of 5 · All projects · 3 filters, 41 hidden");
    expect(footerText({ shown: 5, total: 5, scope: "All projects", more: false, filters: 1, hidden: 0 })).toBe("5 of 5 · All projects · 1 filter");
    expect(footerText({ shown: 5, total: 5, scope: "All projects", more: false, filters: 2, hidden: null })).toBe("5 of 5 · All projects · 2 filters");
    expect(footerText({ shown: 100, total: 412, scope: "DM", more: true, filters: 1, hidden: 7 })).toBe("100 of 412 · DM · 1 filter, 7 hidden · more rows load on scroll");
    expect(footerText({ shown: 5, total: 5, scope: "All projects", more: false, filters: 0, hidden: 9 })).toBe("5 of 5 · All projects");
  });
});

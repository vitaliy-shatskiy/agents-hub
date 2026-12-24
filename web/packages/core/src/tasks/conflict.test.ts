import { describe, expect, it } from "vitest";
import { fieldConflict } from "./conflict";

describe("fieldConflict", () => {
  it("their write left my field alone: resend", () => expect(fieldConflict("a", "b", "a")).toBe("resend"));
  it("they wrote what I wrote: nothing to send", () => expect(fieldConflict("a", "b", "b")).toBe("nothing"));
  it("they changed my field to something else: conflict", () => expect(fieldConflict("a", "b", "c")).toBe("conflict"));
  it("null is a value", () => expect(fieldConflict(null, "b", "c")).toBe("conflict"));
  it("clearing a field they left alone: resend", () => expect(fieldConflict("a", null, "a")).toBe("resend"));
  it("they cleared it too: nothing", () => expect(fieldConflict("a", null, null)).toBe("nothing"));
  it("they cleared what I changed: conflict", () => expect(fieldConflict("a", "b", null)).toBe("conflict"));
  it("a field I did not change takes theirs: nothing, never a conflict", () => {
    expect(fieldConflict("a", "a", "c")).toBe("nothing");
    expect(fieldConflict(null, null, "c")).toBe("nothing");
  });
  it("the empty string is not null", () => expect(fieldConflict("", "b", null)).toBe("conflict"));
});

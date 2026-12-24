import { describe, expect, it } from "vitest";
import { returnPath } from "./returnPath";

describe("returnPath (D122)", () => {
  it("an internal path is kept", () => {
    expect(returnPath("/facts/F-311?x=1")).toBe("/facts/F-311?x=1");
    expect(returnPath("/")).toBe("/");
  });
  it("anything else goes to Tasks", () => {
    for (const bad of [null, undefined, "", "facts", "//evil.example/x", "/\\evil.example", "https://evil.example/", "/a\nb", "/a\u0085b"]) expect(returnPath(bad), String(bad)).toBe("/tasks");
  });
});

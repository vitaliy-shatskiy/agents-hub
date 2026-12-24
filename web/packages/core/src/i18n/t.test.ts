import { describe, expect, it } from "vitest";
import { t } from "./t";

describe("t", () => {
  it("returns the English string", () => expect(t("app.title")).toBe("Agents Hub"));
  it("fills every placeholder", () => expect(t("list.count", { shown: 100, total: 2500 })).toBe("100 of 2500"));
  it("a missing variable fails loudly", () => expect(() => t("list.count", { shown: 1 })).toThrow(/total/));
});

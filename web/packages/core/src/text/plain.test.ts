import { describe, expect, it } from "vitest";
import { plainText } from "./plain";

describe("plainText (the Waiting card must not print **bold** marks or backticks)", () => {
  it("drops inline marks and keeps the words", () => {
    expect(plainText("Ship **now** or `later`? See [the plan](https://x/plan) and *why*, ~~not~~ _this_.")).toBe("Ship now or later? See the plan and why, not this.");
  });
  it("drops line-start markers and joins the lines", () => {
    expect(plainText("## Question\n> quoted\n- one\n- [x] two\n1. three\n```\ncode line\n```")).toBe("Question quoted one two three code line");
  });
  it("leaves plain words alone: snake_case, 2*3*4, a lone asterisk", () => {
    expect(plainText("keep snake_case_name and 2*3*4 * here")).toBe("keep snake_case_name and 2*3*4 * here");
  });

  it("keeps a code span's text whole, marks and all", () => {
    expect(plainText("Edit `__init__.py` and `a*b*c`")).toBe("Edit __init__.py and a*b*c");
  });
  it("honours backslash escapes", () => {
    expect(plainText("a \\*literal\\* star and \\_under\\_")).toBe("a *literal* star and _under_");
  });
  it("a link target with parentheses ends at its balanced paren", () => {
    expect(plainText("See [docs](https://x/a_(b)) now")).toBe("See docs now");
  });
  it("leaves the lines inside a code fence alone", () => {
    expect(plainText("Run:\n```\n# not a heading\n- not a list\n```\ndone")).toBe("Run: # not a heading - not a list done");
  });
});

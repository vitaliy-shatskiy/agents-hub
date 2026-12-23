import { describe, expect, it } from "vitest";
import { defaultGraphUrl, formatGraphUrl, parseGraphUrl, selectionOf, type GraphUrl } from "./url";

const full: GraphUrl = {
  focus: "task:DEMO-12",
  mode: "path",
  depth: 3,
  to: "file:docs/spec.md",
  path: 2,
  selected: "fact:41",
  hiddenNodeTypes: ["fact", "doc", "missing"],
  hiddenEdgeTypes: ["mentions", "touched-by"],
  level: "middle",
  open: { "pile:-1:fact": 24, "pile:2:task": 12 },
  freshness: true,
  project: "DM",
  org: "work",
  asOf: "2026-10-09T12:30:00.000Z",
};

describe("graph url", () => {
  it("round trip for every field", () => {
    const s = formatGraphUrl(full);
    expect(parseGraphUrl(s)).toEqual(full);
    expect(formatGraphUrl(parseGraphUrl(s))).toBe(s);
    // each field alone, so no field rides on another
    const d = defaultGraphUrl();
    for (const k of Object.keys(full) as (keyof GraphUrl)[]) {
      const one = { ...d, [k]: full[k] };
      expect(parseGraphUrl(formatGraphUrl(one)), k).toEqual(one);
    }
    expect(parseGraphUrl(formatGraphUrl({ ...d, mode: "impact", depth: 4 }))).toMatchObject({ mode: "impact", depth: 4 });
  });

  it("defaults are omitted; keys in a fixed order", () => {
    expect(formatGraphUrl(defaultGraphUrl())).toBe("");
    expect(formatGraphUrl({ ...defaultGraphUrl(), focus: "task:a" })).toBe("?focus=task%3Aa");
    const s = formatGraphUrl(full);
    const keys = [...new URLSearchParams(s).keys()];
    expect(keys).toEqual(["focus", "mode", "depth", "to", "path", "sel", "hide", "hide", "hide", "hideEdges", "hideEdges", "level", "open", "open", "fresh", "project", "org", "asof"]);
    // lists in vocabulary order, open piles by id, whatever order the state holds them in
    const shuffled = { ...full, hiddenNodeTypes: ["missing", "fact", "doc", "fact"], open: { "pile:2:task": 12, "pile:-1:fact": 24 } } as GraphUrl;
    expect(formatGraphUrl(shuffled)).toBe(s);
  });

  it("garbage -> defaults", () => {
    const d = defaultGraphUrl();
    expect(parseGraphUrl("")).toEqual(d);
    expect(parseGraphUrl("?mode=x&depth=two&path=9&level=huge&fresh=yes&asof=1&focus=&to=&sel=&project=&org=")).toEqual(d);
    expect(parseGraphUrl("?depth=1.5")).toEqual(d);
    expect(parseGraphUrl("?asof=2026-13-45T99:00")).toEqual(d);
    expect(parseGraphUrl("?asof=yesterday")).toEqual(d);
  });

  it("asof is a strict instant", () => {
    const d = defaultGraphUrl();
    expect(parseGraphUrl("?asof=2026-02-30T12:30:00Z")).toEqual(d); // no 30 February
    expect(parseGraphUrl("?asof=2026-10-09T12:30")).toEqual(d); // no offset
    expect(parseGraphUrl("?asof=2026-10-09T12:30:00")).toEqual(d); // no offset
    expect(parseGraphUrl("?asof=2026-10-09")).toEqual(d); // a date, not an instant
    expect(parseGraphUrl("?asof=2026-10-09T24:00:00Z")).toEqual(d);
    expect(parseGraphUrl("?asof=2026-10-09T12:30:00%2B25:00")).toEqual(d);
    expect(parseGraphUrl("?asof=2026-10-09T12:30:00%2B03:00").asOf).toBe("2026-10-09T12:30:00+03:00");
    expect(parseGraphUrl("?asof=2028-02-29T00:00:00.5Z").asOf).toBe("2028-02-29T00:00:00.5Z");
    expect(parseGraphUrl("?asof=2026-02-29T00:00:00Z")).toEqual(d);
    // one unknown value drops that param, the others stay
    expect(parseGraphUrl("?hide=fact&hide=nope&hideEdges=cites")).toEqual({ ...d, hiddenEdgeTypes: ["cites"] });
    expect(parseGraphUrl("?open=pile:1:fact:12&open=pile:1:fact:13")).toEqual(d);
    expect(parseGraphUrl("?open=pile:1:nope:12")).toEqual(d);
    expect(parseGraphUrl("?open=more:1:fact:12")).toEqual(d);
    expect(parseGraphUrl("?open=pile:1:fact:0")).toEqual(d);
    expect(parseGraphUrl("?open=pile:1:fact:12&level=far")).toEqual({ ...d, open: { "pile:1:fact": 12 }, level: "far" });
  });

  it("depth 4 in neighbourhood -> 3", () => {
    expect(parseGraphUrl("?depth=4").depth).toBe(3);
    expect(parseGraphUrl("?depth=9&mode=i").depth).toBe(4);
    expect(parseGraphUrl("?depth=0").depth).toBe(1);
    expect(parseGraphUrl("?depth=4&mode=i").depth).toBe(4);
    expect(parseGraphUrl("?depth=2").depth).toBe(2);
  });

  it("the selection is sel, else the focus; Path starts with none", () => {
    expect(selectionOf(parseGraphUrl("?focus=task:F"))).toBe("task:F");
    expect(selectionOf(parseGraphUrl("?focus=task:F&sel=card:A"))).toBe("card:A");
    expect(selectionOf(parseGraphUrl("?focus=task:F&mode=p"))).toBeNull();
    expect(selectionOf(parseGraphUrl(""))).toBeNull();
  });
});

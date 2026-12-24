import { describe, expect, it } from "vitest";
import type { BandLayoutInput } from "../layout/bands";
import { deriveLandscape, landscapeBands } from "./landscape";
import { rawEdge, rawNode, setOf } from "./testing/build";
import { defaultAtlasUrl } from "./url";

const ctx = { viewport: { width: 1920, height: 1080 }, diff: null };

describe("deriveLandscape", () => {
  it('draws its thirteen kind groups only: a kind outside them (a file, a doc, a tool, a hook verb) is left off, no "Other" group', () => {
    const set = setOf(
      "landscape",
      [rawNode("skill:a"), rawNode("rule:r"), rawNode("file:b.md"), rawNode("doc:d"), rawNode("tool:t"), rawNode("hook-verb:v")],
      [rawEdge("1", "skill:a", "references", "file:b.md"), rawEdge("2", "skill:a", "references", "rule:r"), rawEdge("3", "tool:t", "references", "doc:d")],
    );
    const c = deriveLandscape(set, { ...defaultAtlasUrl("landscape"), zoom: "near" }, ctx);
    const input = c.input as BandLayoutInput;
    expect(input.groups.map((g) => g.id)).toEqual(["kind:rule", "kind:skill"]);
    expect(input.nodes.map((n) => n.type).sort()).toEqual(["rule", "skill"]);
    expect(input.edges.map((e) => e.id)).toEqual(["2"]);
    expect(c.nodeRows.map((r) => r.type)).toEqual(["rule", "skill"]);
    expect(c.nodeRows.every((r) => landscapeBands.flat().includes(r.type))).toBe(true);
    // left off by the view's rule, not lost: nothing counts as "could not place"
    expect(c.notPlaced).toBe(0);
    expect(c.badge).toEqual({ nodes: 2, edges: 1 });
  });
});

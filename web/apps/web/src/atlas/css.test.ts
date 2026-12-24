import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";

// The Atlas canvas keeps its scrollbar gutter. The Graph explorer and the task card's snippet share the class and
// must not change with it.
const css = (rel: string) => readFileSync(join(import.meta.dirname, "..", rel), "utf8");
const rules = (text: string, property: string) => [...text.matchAll(/([^{}]+)\{([^{}]*)\}/g)].filter((m) => (m[2] as string).includes(property)).map((m) => (m[1] as string).replace(/\/\*[\s\S]*?\*\//g, "").trim());

describe("the stable scrollbar gutter is scoped to the Atlas", () => {
  it("graph.css gives the shared scroller no gutter rule; atlas.css gives it one inside the Atlas body only", () => {
    expect(rules(css("graph/graph.css"), "scrollbar-gutter")).toEqual([]);
    expect(rules(css("atlas/atlas.css"), "scrollbar-gutter")).toEqual([".ah-atlas__body .ah-graph__canvas"]);
  });
});

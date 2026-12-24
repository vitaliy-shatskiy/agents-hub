import { readFileSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";

// jsdom lays nothing out: the rules that place the Graph's own boxes are pinned by their text.
const css = (rel: string) => readFileSync(join(import.meta.dirname, "..", rel), "utf8");
const body = (text: string, selector: string) => [...text.replace(/\/\*[\s\S]*?\*\//g, "").matchAll(/([^{}]+)\{([^{}]*)\}/g)].find((m) => (m[1] as string).trim() === selector)?.[2] ?? "";

describe("graph.css", () => {
  it("an empty state fills the canvas's row so its words sit in the canvas's middle, not at its left edge", () => {
    expect(body(css("graph/graph.css"), ".ah-graph__body > .ah-emptystate")).toMatch(/flex:\s*1 1 auto/);
  });
});

describe("shell.css: the toolbar's search field", () => {
  it("its words are one line high (not the kit input's 100 % box), so the field's centring places them", () => {
    expect(body(css("shell/shell.css"), ".ah-topbar__placeholder")).toMatch(/height:\s*auto/);
  });
});

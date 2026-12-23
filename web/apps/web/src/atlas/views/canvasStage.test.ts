import { describe, expect, it } from "vitest";
import type { GraphLayout, Id, Line, SelectedLayout, Tone } from "@agentshub/core/layout/types";
import { fitScale, fitScaleMin, plateEdgesMax, quietPlates } from "./canvasStage";

const box = { x: 0, y: 0, w: 10, h: 10 };
const line = (id: Id, a: Id, b: Id, ids: Id[], tone: Tone): Line & { tone: Tone } => ({
  id,
  ids,
  a,
  b,
  type: "runs",
  kind: "bus",
  points: [
    [0, 0],
    [10, 0],
  ],
  headA: false,
  headB: true,
  towardFocus: false,
  planned: false,
  origin: "file",
  capped: false,
  zone: null,
  tone,
});
const label = (id: Id) => ({ line: id, box, text: "runs", icon: "file" as const });

function selected(n: number): { layout: GraphLayout; view: SelectedLayout } {
  const base = line("base", "group:g", "s", ["b0", "b1"], "selected");
  const own = Array.from({ length: n }, (_, i) => line(`own${i}`, "s", `t${i}`, [`e${i}`], "selected"));
  const other = line("other", "x", "y", ["o"], "dimmed");
  const layout = { lines: [base, other] } as unknown as GraphLayout;
  const view = { lines: [other, base, ...own], labels: [label("other"), label("base"), ...own.map((x) => label(x.id))], dropped: 0, counts: {} } as unknown as SelectedLayout;
  return { layout, view };
}

describe("quietPlates", () => {
  it("a selected node with 14 edges or fewer keeps every plate: the same object", () => {
    const { layout, view } = selected(plateEdgesMax - 2);
    expect(quietPlates(layout, view)).toBe(view);
  });

  it("with more than 14 edges the lines drawn for it alone lose their plates; the base picture's lines keep theirs", () => {
    const { layout, view } = selected(plateEdgesMax - 1);
    const out = quietPlates(layout, view);
    expect(out.labels.map((b) => b.line)).toEqual(["other", "base"]);
    expect(out.lines).toBe(view.lines);
    expect(out.dropped).toBe(0);
  });

  it("nothing selected changes nothing, however many lines", () => {
    const { layout, view } = selected(30);
    const none = { ...view, lines: view.lines.map((x) => ({ ...x, tone: "strong" as const })) };
    expect(quietPlates(layout, none)).toBe(none);
  });
});
describe("fitScale", () => {
  it("a picture that fits keeps its size; a wider or taller one scales to the canvas", () => {
    expect(fitScale({ width: 800, height: 400 }, { width: 1218, height: 650 })).toBe(1);
    // 10 directories lay out 1240 px wide on a 1218 px canvas.
    expect(fitScale({ width: 1240, height: 300 }, { width: 1218, height: 650 })).toBeCloseTo(1218 / 1240, 6);
    expect(fitScale({ width: 600, height: 700 }, { width: 1218, height: 650 })).toBeCloseTo(650 / 700, 6);
  });
  it("below the legible minimum it does not scale: null, the picture opens at its own size", () => {
    expect(fitScaleMin).toBe(0.8);
    expect(fitScale({ width: 1218 / 0.8, height: 300 }, { width: 1218, height: 650 })).toBeCloseTo(0.8, 6);
    expect(fitScale({ width: 1218 / 0.79, height: 300 }, { width: 1218, height: 650 })).toBeNull();
  });
  it("a canvas not laid out yet scales nothing", () => {
    expect(fitScale({ width: 5000, height: 300 }, { width: 0, height: 0 })).toBe(1);
  });
});

import { describe, expect, it } from "vitest";
import type { GraphLayout, Id, Line, SelectedLayout, Tone } from "@agentshub/core/layout/types";
import { plateEdgesMax, quietPlates } from "./canvasStage";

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

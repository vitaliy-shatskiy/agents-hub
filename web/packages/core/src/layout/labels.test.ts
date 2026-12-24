import { describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { selectLayout } from "./select";
import { labelProblems } from "./testing/audit";
import { base, brackets, edge, EDGE_TYPES, fan, FOCUS, jumpsAcross, node, pathOf, piled401, plateStub, star, withDegrees } from "./testing/graphs";
import type { GraphLayout, GraphLayoutInput, SelectedLayout } from "./types";

const twelve = (): GraphLayoutInput =>
  withDegrees({
    ...base(),
    focus: FOCUS,
    nodes: [node(FOCUS, 0), node("m", 1)],
    edges: Array.from({ length: 12 }, (_, k) => edge(`e:${String(k).padStart(2, "0")}`, FOCUS, "m", { type: EDGE_TYPES[k % 3] as string })),
  });

const FOCUS_OF_PATH = "p:from";
const TO_OF_PATH = "p:to";

describe("labels", () => {
  it("labels only on lines of the focus and the selected node", () => {
    const l = layoutGraph(fan(3, 5));
    const sel = "n:2:002";
    const s = selectLayout(l, { selected: sel }, plateStub);
    expect(s.labels.length).toBeGreaterThan(0);
    const byId = new Map(s.lines.map((x) => [x.id, x]));
    for (const lab of s.labels) {
      const x = byId.get(lab.line);
      expect(x && [x.a, x.b].some((e) => e === sel || e === FOCUS)).toBe(true);
    }
    expect(s.labels.length + s.dropped).toBe(s.lines.filter((x) => [x.a, x.b].some((e) => e === sel || e === FOCUS)).length);
  });

  it("path mode: every line of the chosen path and every line of both ends is labelled", () => {
    const l = layoutGraph(pathOf([2, 3, 3]));
    for (const path of [0, 1, 2] as const) {
      const s = selectLayout(l, { selected: null, path }, plateStub);
      const chosen = s.lines
        .filter((x) => x.onPath === path)
        .map((x) => x.id)
        .sort();
      expect(chosen.length).toBeGreaterThan(1);
      expect(
        s.labels
          .map((x) => x.line)
          .filter((id) => chosen.includes(id))
          .sort(),
      ).toEqual(chosen);
      // the "to" end's lines are labelled like the "from" end's, on every path
      const toLines = s.lines
        .filter((x) => x.a === TO_OF_PATH || x.b === TO_OF_PATH)
        .map((x) => x.id)
        .sort();
      expect(toLines.length).toBeGreaterThan(1);
      expect(
        s.labels
          .map((x) => x.line)
          .filter((id) => toLines.includes(id))
          .sort(),
      ).toEqual(toLines);
      // the paths not chosen stay unlabelled past the two ends' own lines
      const ends = [FOCUS_OF_PATH, TO_OF_PATH];
      for (const lab of s.labels) {
        const x = s.lines.find((y) => y.id === lab.line);
        expect(x?.onPath === path || ends.includes(x?.a ?? "") || ends.includes(x?.b ?? "")).toBe(true);
      }
      expect(labelProblems(l, s, plateStub)).toEqual([]);
    }
  });

  it("the plate is the text's width: a mixed line of 12 edges gets plate(\"12 edges\"), the label's text is that text and its box is that width", () => {
    const l = layoutGraph(twelve());
    const s = selectLayout(l, { selected: null }, plateStub);
    expect(l.lines[0]?.type).toBe("mixed");
    expect(s.labels).toEqual([{ line: "f:0|m", box: expect.objectContaining({ w: 12 + 7 * 8, h: 20 }) as unknown, text: "12 edges", icon: "file" }]);
    const custom = selectLayout(l, { selected: null }, () => ({ text: "twelve", width: 51 }));
    expect(custom.labels[0]).toMatchObject({ text: "twelve", box: { w: 51 } });
  });

  it("a label sits centred on the free part of its run first (a bus run and a bracket's lane)", () => {
    const centredIn = (l: GraphLayout, s: SelectedLayout) => (line: string) => {
      const z = l.lines.find((x) => x.id === line)?.zone;
      const b = s.labels.find((x) => x.line === line)?.box;
      if (!z || !b) return "missing";
      if (z.from[1] === z.to[1]) return b.x === Math.min(z.from[0], z.to[0]) + Math.floor((Math.abs(z.to[0] - z.from[0]) - b.w) / 2);
      return b.y === Math.min(z.from[1], z.to[1]) + Math.floor((Math.abs(z.to[1] - z.from[1]) - b.h) / 2);
    };
    const l = layoutGraph(brackets());
    expect(centredIn(l, selectLayout(l, { selected: "b:0" }, plateStub))("f:0|b:0")).toBe(true);
    // a bracket between two columns (the margin beyond the last column is too narrow for its plate)
    const j = jumpsAcross();
    const k = layoutGraph(withDegrees({ ...j, edges: [...j.edges, edge("e:br", "r:1", "r:2", { type: "mentions" })] }));
    expect(centredIn(k, selectLayout(k, { selected: "r:1" }, plateStub))("r:1|r:2")).toBe(true);
  });

  it("a bracket beyond the last column gets its label: the margin keeps 96 px after its last lane; a wider plate is dropped and counted", () => {
    const l = layoutGraph(brackets());
    const last = Math.max(...l.nodes.map((n) => n.box.x + n.box.w));
    expect(l.width - last).toBe(16 + 8 * 5 + 96);
    const s = selectLayout(l, { selected: "b:0" }, plateStub);
    expect(s.labels.find((x) => x.line === "b:0|b:1")).toBeDefined();
    // the outermost bracket (lane 56): a plate of 92 fits beside it, 93 does not
    const outer = (w: number) => selectLayout(l, { selected: "b:0" }, (x) => (x.id === "b:0|b:4" ? { text: "x", width: w } : plateStub(x)));
    expect(outer(92).labels.some((x) => x.line === "b:0|b:4")).toBe(true);
    expect(outer(93).labels.some((x) => x.line === "b:0|b:4")).toBe(false);
    expect(outer(93).dropped).toBe(outer(92).dropped + 1);
  });

  it("a label never intersects a node, a group title or another label, and lies inside its zone; when no candidate fits it is dropped and counted", () => {
    const cases = [fan(3, 5), brackets(), star(40), piled401({ open: 2 }), pathOf([2, 3, 3]), jumpsAcross(), { ...fan(5, 6), viewport: { width: 1920, height: 1080 } }];
    for (const i of cases) {
      const l = layoutGraph(i);
      for (const n of l.nodes) expect(labelProblems(l, selectLayout(l, { selected: n.id }, plateStub), plateStub)).toEqual([]);
    }
    const l = layoutGraph(star(6));
    const wide = selectLayout(l, { selected: null }, () => ({ text: "x".repeat(80), width: 600 }));
    expect(wide.labels).toEqual([]);
    expect(wide.dropped).toBe(6);
    const oneFits = selectLayout(l, { selected: null }, (x) => (x.b === "s:000" ? { text: "ok", width: 40 } : { text: "no", width: 600 }));
    expect([oneFits.labels.length, oneFits.dropped]).toEqual([1, 5]);
  });

  it("a label that would cover another takes the next place along its run", () => {
    // two selected-node lines into one far node at ports 0 and -8: their plates (20 px high) cannot share x; a 300 px gap
    // leaves the second one room at the head end beside the first, centred one (a 152 px gap holds only one of them)
    const i = withDegrees({
      ...base(),
      metrics: { gap: 300 },
      focus: FOCUS,
      nodes: [node(FOCUS, 0), node("a", 1), node("b", 1), node("t", 2, { via: "a" })],
      edges: [edge("e:a", FOCUS, "a"), edge("e:b", FOCUS, "b"), edge("e:at", "a", "t"), edge("e:bt", "b", "t")],
    });
    const l = layoutGraph(i);
    const s = selectLayout(l, { selected: "t" }, plateStub);
    expect(labelProblems(l, s, plateStub)).toEqual([]);
    const boxes = s.labels.filter((x) => x.line.endsWith("|t")).map((x) => x.box.x);
    expect(boxes).toHaveLength(2);
    expect(boxes[0]).not.toBe(boxes[1]);
  });

  it("a selected node's lines are labelled by edge type, then id - its jumps among its base lines; then the focus's", () => {
    const l = layoutGraph(jumpsAcross());
    const asked: string[] = [];
    selectLayout(l, { selected: "l:1" }, (x) => {
      asked.push(x.id);
      return plateStub(x);
    });
    // l:1's lines: f:0|l:1 links, l:1|r:2 links (a jump), l:1|r:1 blocks (a jump); then the focus's other lines
    expect(asked.slice(0, 3)).toEqual(["f:0|l:1", "l:1|r:2", "l:1|r:1"]);
    expect(asked.slice(3)).toEqual(["f:0|l:2", "f:0|r:1", "f:0|r:2"]);
  });

  it("plates take the caller's labelH", () => {
    const l = layoutGraph({ ...fan(3, 5), metrics: { labelH: 30 } });
    expect(l.labelH).toBe(30);
    const s = selectLayout(l, { selected: null }, plateStub);
    expect(s.labels.length).toBeGreaterThan(0);
    for (const lab of s.labels) expect(lab.box.h).toBe(30);
    expect(labelProblems(l, s, plateStub)).toEqual([]);
  });
});

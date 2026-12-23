import { describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { selectLayout } from "./select";
import { lineProblems } from "./testing/audit";
import { expectGolden } from "./testing/golden";
import { capped, fan, FOCUS, jumpsAcross, pathOf, piled401, plateStub } from "./testing/graphs";
import { toSvg } from "./testing/svg";
import type { GraphLayout, Id, Line } from "./types";

const pick = (l: GraphLayout, pred: (n: GraphLayout["nodes"][number]) => boolean) => l.nodes.find(pred)?.id as Id;

describe("selection phase", () => {
  it("selection never moves a node or a line: boxes, groups and the points of every line present in both deep-equal for selected = null, the focus, a hop-3 node, a pile", () => {
    for (const i of [fan(3, 5), piled401({ open: 1 })]) {
      const l = layoutGraph(i);
      const before = JSON.stringify(l);
      const none = selectLayout(l, { selected: null }, plateStub);
      const targets = [FOCUS, pick(l, (n) => n.column === 3), pick(l, (n) => n.kind === "pile"), pick(l, (n) => n.kind === "stack")].filter(Boolean);
      for (const t of targets) {
        const s = selectLayout(l, { selected: t }, plateStub);
        for (const x of s.lines) {
          const same = none.lines.find((y) => y.id === x.id);
          if (same) expect(x.points).toEqual(same.points);
          const routed = [...l.lines, ...l.jumps].find((y) => y.id === x.id);
          expect(x.points).toEqual(routed?.points);
        }
      }
      expect(JSON.stringify(l)).toBe(before);
    }
  });

  it("counts are the layout's object for every selection", () => {
    const l = layoutGraph(jumpsAcross());
    for (const t of [null, FOCUS, "l:1", "r:3"]) expect(selectLayout(l, { selected: t }, plateStub).counts).toBe(l.counts);
  });

  it("the selected node's lines are 'selected' and last; the walk's own and the focus's strong; the rest dimmed", () => {
    const i = fan(3, 5);
    const l = layoutGraph({ ...i, edges: [...i.edges, { id: "e:extra", from: "n:2:000", to: "n:3:004", type: "cites", origin: "user" }] });
    const sel = "n:2:000";
    const s = selectLayout(l, { selected: sel }, plateStub);
    const tones = s.lines.map((x) => x.tone);
    const first = tones.indexOf("selected");
    expect(first).toBeGreaterThan(0);
    expect(tones.slice(first).every((t) => t === "selected")).toBe(true);
    for (const x of s.lines) {
      const mine = x.a === sel || x.b === sel;
      expect(x.tone).toBe(mine ? "selected" : x.towardFocus ? "strong" : "dimmed");
    }
    const other = selectLayout(l, { selected: FOCUS }, plateStub);
    expect(other.lines.find((x) => x.ids.includes("e:extra"))?.tone).toBe("dimmed");
    expect(other.lines.find((x) => x.ids.includes("e:2:000"))?.tone).toBe("strong");
  });

  it("a selected node's jumps and capped lines appear, nobody else's", () => {
    const j = layoutGraph(jumpsAcross());
    expect(selectLayout(j, { selected: null }, plateStub).lines.some((x) => x.kind === "jump")).toBe(false);
    const s = selectLayout(j, { selected: "l:1" }, plateStub);
    expect(s.lines.filter((x) => x.kind === "jump").map((x) => x.id)).toEqual(["l:1|r:2", "l:1|r:1"]);
    const c = layoutGraph(capped(10));
    expect(selectLayout(c, { selected: "k:1" }, plateStub).lines.map((x) => x.id)).toEqual(["f:0|k:0", "f:0|k:1"]);
    expect(selectLayout(c, { selected: "k:2" }, plateStub).lines.map((x) => [x.id, x.tone])).toEqual([
      ["f:0|k:0", "strong"],
      ["f:0|k:1", "strong"],
      ["f:0|k:2", "selected"],
    ]);
  });

  it("a hand-made layout's selectLines: the selected node's own appear (tone selected), nobody else's; nothing moves; counts are the layout's object", () => {
    const l = layoutGraph(fan(3, 5));
    const src = l.lines[0] as Line;
    const extra: Line = {
      ...src,
      id: "sel:x",
      a: "n:1:001",
      b: "n:2:003",
      points: [
        [1, 1],
        [1, 9],
      ],
    };
    const withSel: GraphLayout = { ...l, selectLines: [extra] };
    const s = selectLayout(withSel, { selected: "n:1:001" }, plateStub);
    expect(s.lines.find((x) => x.id === "sel:x")).toMatchObject({ tone: "selected", points: extra.points });
    expect(selectLayout(withSel, { selected: "n:1:002" }, plateStub).lines.some((x) => x.id === "sel:x")).toBe(false);
    expect(s.counts).toBe(l.counts);
    const plain = selectLayout(l, { selected: "n:1:001" }, plateStub);
    expect(s.lines.filter((x) => x.id !== "sel:x")).toEqual(plain.lines);
  });

  it("path mode: the chosen path strong, the others dimmed", () => {
    const l = layoutGraph(pathOf([2, 3, 3]));
    for (const path of [0, 1, 2] as const) {
      const s = selectLayout(l, { selected: null, path }, plateStub);
      for (const x of s.lines) expect(x.tone).toBe(x.onPath === path ? "strong" : "dimmed");
    }
    expect(
      selectLayout(l, { selected: null }, plateStub)
        .lines.filter((x) => x.tone === "strong")
        .every((x) => x.onPath === 0),
    ).toBe(true);
  });

  it("the drawn lines with one node's jumps still never overlap", () => {
    const l = layoutGraph(jumpsAcross());
    for (const n of l.nodes) expect(lineProblems(selectLayout(l, { selected: n.id }, plateStub).lines, l)).toEqual([]);
  });

  it("golden fan-3x5-selected", () => {
    const l = layoutGraph(fan(3, 5));
    const s = selectLayout(l, { selected: "n:2:001" }, plateStub);
    expectGolden("fan-3x5-selected", s, toSvg(l, s));
  });
});

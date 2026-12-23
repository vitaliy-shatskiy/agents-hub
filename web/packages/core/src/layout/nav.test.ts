import { describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { nearestInDirection } from "./nav";
import { base, FOCUS, node, star } from "./testing/graphs";
import type { GraphLayout } from "./types";

const centre = (l: GraphLayout, id: string) => {
  const b = l.nodes.find((n) => n.id === id)?.box ?? { x: 0, y: 0, w: 0, h: 0 };
  return [b.x + b.w / 2, b.y + b.h / 2] as const;
};

describe("nearest node in a direction", () => {
  it("nearest: right of the focus picks the hop-1 node closest along + 2x across; ties by id; none -> null", () => {
    const l = layoutGraph(star(7));
    const right = l.nodes.filter((n) => n.column === 1).map((n) => n.id);
    const [fx, fy] = centre(l, FOCUS);
    const score = (id: string) => {
      const [x, y] = centre(l, id);
      return Math.abs(x - fx) + 2 * Math.abs(y - fy);
    };
    const best = [...right].sort((a, b) => score(a) - score(b) || (a < b ? -1 : 1))[0];
    expect(nearestInDirection(l, FOCUS, "right")).toBe(best);
    // centred by whole rows, so one node is level with the focus
    expect(score(best as string)).toBe(352);
    expect(nearestInDirection(l, right[0] as string, "right")).toBeNull();
    expect(nearestInDirection(l, right[0] as string, "up")).toBeNull();
    expect(nearestInDirection(l, right[0] as string, "down")).toBe(right[1]);
    expect(nearestInDirection(l, "nobody", "down")).toBeNull();
  });

  it("ties by id", () => {
    // the focus between two column-1 nodes at equal distance: two rows, the focus centred on the first by floor
    const l = layoutGraph({ ...base(), focus: FOCUS, nodes: [node(FOCUS, 0), node("b", 1), node("a", -1)], edges: [] });
    expect(nearestInDirection(l, "a", "right")).toBe(FOCUS);
    const three = layoutGraph({ ...base(), focus: FOCUS, nodes: [node(FOCUS, 0), node("z", 1), node("y", 1), node("x", 1)], edges: [] });
    // column 1: x, y, z (by name), the focus level with y; up from y: x
    expect(nearestInDirection(three, "y", "up")).toBe("x");
    const twins = layoutGraph({ ...base(), focus: FOCUS, nodes: [node(FOCUS, 0), node("q", 1), node("p", -1)], edges: [] });
    expect(nearestInDirection(twins, FOCUS, "up")).toBeNull();
    const t = layoutGraph({ ...base(), focus: FOCUS, nodes: [node(FOCUS, 0), node("q", 1, { name: "1" }), node("p", 1, { name: "2" }), node("r", -1, { name: "1" }), node("s", -1, { name: "2" })], edges: [] });
    // from the focus (level with the first row): left r and right q at equal scores; up: none; down: p and s tie -> p
    expect(nearestInDirection(t, FOCUS, "down")).toBe("p");
  });
});

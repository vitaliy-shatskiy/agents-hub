import { describe, expect, it } from "vitest";
import { layoutGraph } from "./layout";
import { expectGolden } from "./testing/golden";
import { chain, withDegrees } from "./testing/graphs";
import { toSvg } from "./testing/svg";
import type { GraphLayoutInput } from "./types";

const xs = (l: ReturnType<typeof layoutGraph>) => [...new Set(l.nodes.map((n) => n.box.x))].sort((a, b) => a - b);
/** chain(3) without its outermost left node: six columns, -2..3. */
const six = (): GraphLayoutInput => {
  const c = chain(3);
  return withDegrees({ ...c, nodes: c.nodes.filter((n) => n.id !== "c:-3"), edges: c.edges.filter((e) => e.from !== "c:-3" && e.to !== "c:-3") });
};

describe("coordinates", () => {
  it("compact (168, margins 40, column step at least 300) only when standard would scroll and compact would not", () => {
    const at = (i: GraphLayoutInput, width: number) => layoutGraph({ ...i, viewport: { width, height: 1080 } });
    expect(at(six(), 1920).compact).toBe(true);
    expect(at(six(), 1920).width).toBe(2 * 40 + 6 * 168 + 5 * 132);
    expect(xs(at(six(), 1920))).toEqual([0, 1, 2, 3, 4, 5].map((k) => 40 + 300 * k));
    expect(at(six(), 2560).compact).toBe(false);
    expect(at(six(), 2560).width).toBe(2 * 72 + 6 * 200 + 5 * 152);
    // seven columns (the widest valid input): compact is 2,048 wide, so at 1920 both scroll: standard
    expect(at(chain(3), 1920).compact).toBe(false);
    expect(at(chain(3), 2100).compact).toBe(true);
  });

  it("x = margin + the columns and gaps before", () => expect(xs(layoutGraph(chain(3)))).toEqual([0, 1, 2, 3, 4, 5, 6].map((k) => 72 + 352 * k)));

  it("golden compact-1920 (six columns)", () => {
    const l = layoutGraph({ ...six(), viewport: { width: 1920, height: 1080 } });
    expectGolden("compact-1920", l, toSvg(l));
  });
});

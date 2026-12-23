import { describe, expect, it } from "vitest";
import type { BandLayoutInput } from "./bands";
import { stackRanked } from "./bands";
import { bandsCull } from "./bandsCull";
import type { Id } from "./types";

const topK = { far: 3, middle: 8 };
/** Six nodes of one group, n0 the most connected. */
const input = (keep?: Id): BandLayoutInput => ({
  axis: "rows",
  groups: [{ id: "g", band: 0, order: 0, title: "G", type: "x" }],
  nodes: Array.from({ length: 6 }, (_, i) => ({ id: `n${i}`, group: "g", type: "x", name: `n${i}`, degree: 6 - i })),
  edges: [],
  typeOrder: ["x"],
  edgeTypeOrder: [],
  viewport: { width: 1600, height: 900 },
  zoom: "far",
  edgeCap: 40,
  ...(keep === undefined ? {} : { keep }),
});
const drawn = (c: ReturnType<typeof bandsCull>) => (c.kept.get("g") ?? []).map((n) => n.id);

describe("bandsCull: a stack's members in rank order", () => {
  it("a stack carries its members in rank order beside the code-unit order: the next level's first come first (the inspector's 'The next ones')", () => {
    // f is the most connected, a the least: Far draws f, e, d
    const nodes = ["a", "b", "c", "d", "e", "f"].map((id, k) => ({ id, group: "g", type: "x", name: id, degree: k }));
    const s = bandsCull({ ...input(), nodes }, topK).stacks.get("g")!;
    expect(s.members).toEqual(["a", "b", "c"]);
    expect(s.ranked).toEqual(["c", "b", "a"]);
    expect(stackRanked({ ...input(), nodes }, "g")).toEqual(["c", "b", "a"]);
    expect(stackRanked({ ...input(), nodes, zoom: "near" }, "g")).toEqual([]);
  });
});
describe("bandsCull: the selected node is always drawn (the frame's rule)", () => {
  it("a kept node the level would stack takes the last place of its group; the node it replaces goes to the stack", () => {
    const plain = bandsCull(input(), topK);
    expect(drawn(plain)).toEqual(["n0", "n1", "n2"]);
    expect(plain.stacks.get("g")!.members).toEqual(["n3", "n4", "n5"]);

    const kept = bandsCull(input("n5"), topK);
    expect(drawn(kept)).toEqual(["n0", "n1", "n5"]);
    expect(kept.stacks.get("g")!.members).toEqual(["n2", "n3", "n4"]);
    expect(kept.owner.get("n5")).toBe("n5");
    expect(kept.owner.get("n2")).toBe("stack:g");
  });

  it("a kept node the level draws, or an id that is no node, changes nothing", () => {
    expect(drawn(bandsCull(input("n1"), topK))).toEqual(["n0", "n1", "n2"]);
    expect(drawn(bandsCull(input("nobody"), topK))).toEqual(["n0", "n1", "n2"]);
    expect(bandsCull(input("stack:g"), topK).stacks.get("g")!.members).toEqual(["n3", "n4", "n5"]);
  });
});
describe("bandsCull: never a stack of one", () => {
  const four = (o: Partial<BandLayoutInput> = {}): BandLayoutInput => ({ ...input(), nodes: input().nodes.slice(0, 4), ...o });
  it("stackMin 2: the node that would stand alone behind '+1 more' is drawn, in rank order after the top", () => {
    expect(bandsCull(four(), topK).stacks.get("g")!.members).toEqual(["n3"]); // unset: no minimum stack size
    const c = bandsCull(four({ stackMin: 2 }), topK);
    expect(drawn(c)).toEqual(["n0", "n1", "n2", "n3"]);
    expect(c.stacks.size).toBe(0);
    expect(c.owner.get("n3")).toBe("n3");
  });
  it("stackMin 2: two left over are still a stack; a kept node does not make a stack of one", () => {
    const five = { ...input(), nodes: input().nodes.slice(0, 5), stackMin: 2 };
    expect(bandsCull(five, topK).stacks.get("g")!.members).toEqual(["n3", "n4"]);
    expect(bandsCull({ ...five, keep: "n4" }, topK).stacks.get("g")!.members).toEqual(["n2", "n3"]);
    expect(bandsCull(four({ stackMin: 2, keep: "n3" }), topK).stacks.size).toBe(0);
  });
});

import { describe, expect, it } from "vitest";
import { layoutGraph } from "../layout/layout";
import { edgeBuckets } from "../layout/testing/audit";
import { walkF, walkImpact, we, wn } from "./testing/walks";
import { deriveView, layoutInputOf, type DerivedView, type GraphFilter, type WalkData } from "./view";
import type { EdgeType, NodeType } from "./vocab";

const filter = (o: { nodes?: NodeType[]; edges?: EdgeType[]; freshness?: boolean } = {}): GraphFilter => ({
  hiddenNodeTypes: new Set(o.nodes ?? []),
  hiddenEdgeTypes: new Set(o.edges ?? []),
  freshness: o.freshness ?? false,
});
const ids = (v: DerivedView) => v.nodes.map((n) => n.id).sort();
const columns = (v: DerivedView) => Object.fromEntries(v.nodes.map((n) => [n.id, n.column]));
const row = <T>(rows: { type: T; count: number; checked: boolean; disabled?: boolean }[], t: T) => rows.find((r) => r.type === t);
const sumChecked = (rows: { count: number; checked: boolean }[]) => rows.filter((r) => r.checked).reduce((s, r) => s + r.count, 0);
const input = (v: DerivedView) => layoutInputOf(v, { viewport: { width: 2560, height: 1440 }, zoom: "near", openPiles: {} });

describe("deriveView", () => {
  it("all checked: rows sum = nodes in view = 1 + BFS reach", () => {
    const v = deriveView(walkF(), filter());
    // the hand-checked BFS of walkF: the focus, 4 nodes at hop 1, 5 at hop 2; fact:U is reached by no edge
    expect(ids(v)).toEqual(["card-ref:Z", "card:A", "fact:B", "fact:C", "fact:G", "fact:S", "file:H", "script:E", "skill:D", "task:F"]);
    expect(sumChecked(v.nodeRows)).toBe(1 + 9);
    expect(v.badge.nodes).toBe(1 + 9);
    expect(v.edges).toHaveLength(12);
    expect(sumChecked(v.edgeRows)).toBe(12);
    expect(v.unreachable).toBe(0);
    expect(columns(v)).toEqual({
      "task:F": 0,
      "card:A": 1,
      "skill:D": 1,
      "fact:B": -1,
      "fact:C": -1,
      "fact:G": 2,
      "card-ref:Z": 2,
      "script:E": 2,
      "fact:S": 2,
      "file:H": 2,
    });
    expect(v.nodeRows.map((r) => r.type)).toHaveLength(17);
    expect(v.edgeRows.map((r) => r.type)).toEqual(["links", "mentions", "cites", "blocks", "runs", "part-of", "touched-by"]);
    expect(Object.fromEntries(v.nodeRows.filter((r) => r.count > 0).map((r) => [r.type, r.count]))).toEqual({ task: 1, fact: 4, card: 1, skill: 1, script: 1, doc: 1, missing: 1 });
    expect(Object.fromEntries(v.edgeRows.filter((r) => r.count > 0).map((r) => [r.type, r.count]))).toEqual({ links: 2, mentions: 5, cites: 3, runs: 1, "part-of": 1 });
    const a = v.nodes.find((n) => n.id === "card:A");
    expect(a).toMatchObject({ type: "card", via: "task:F", viaType: "links", degree: 5 });
    expect(v.nodes.find((n) => n.id === "card-ref:Z")).toMatchObject({ type: "missing", via: "card:A", viaType: "links" });
    expect(v.edges.find((e) => e.id === "8")).toEqual({ id: "8", from: "card:A", to: "file:H", type: "mentions", origin: "user" });
  });

  it("hiding fact: total drops by the fact row, the row shows its count unchecked, columns of the rest unchanged", () => {
    const all = deriveView(walkF(), filter());
    const v = deriveView(walkF(), filter({ nodes: ["fact"] }));
    expect(row(v.nodeRows, "fact")).toEqual({ type: "fact", count: 4, checked: false });
    expect(v.badge.nodes).toBe(all.badge.nodes - 4);
    expect(v.nodes).toHaveLength(10 - 4);
    expect(ids(v)).toEqual(["card-ref:Z", "card:A", "file:H", "script:E", "skill:D", "task:F"]);
    const before = columns(all);
    for (const [id, c] of Object.entries(columns(v))) expect(c, id).toBe(before[id]);
    // edges with a fact end leave with it: F-A, F-D, D-E, A-H, D-A, A-Z stay
    expect(v.edges.map((e) => e.id).sort()).toEqual(["1", "12", "4", "5", "8", "9"]);
    expect(v.badge.edges).toBe(6);
  });

  it("hiding mentions: nodes only reached through mentions leave, counted as unreachable", () => {
    const v = deriveView(walkF(), filter({ edges: ["mentions"] }));
    expect(ids(v)).toEqual(["card-ref:Z", "card:A", "fact:B", "fact:C", "fact:G", "file:H", "task:F"]);
    expect(v.unreachable).toBe(3); // skill:D, script:E, fact:S
    expect(v.badge.nodes).toBe(7);
    // file:H is now reached from fact:C by cites: the left side
    expect(columns(v)["file:H"]).toBe(-2);
    // the unchecked row says what it hides: mentions edges between nodes in view (B-H, A-H)
    expect(row(v.edgeRows, "mentions")).toEqual({ type: "mentions", count: 2, checked: false });
    expect(v.edges.map((e) => e.id).sort()).toEqual(["1", "10", "12", "2", "3", "6"]);
    expect(v.badge.edges).toBe(6);
  });

  it("a walk node no edge reaches is neither in view nor unreachable", () => {
    const v = deriveView(walkF(), filter({ edges: ["links"] }));
    // without e1 card:A is reached at hop 2 (via skill:D, e9): card-ref:Z (only by links) and fact:G (now past the depth)
    // leave; fact:U, which no edge of any type reaches, is not counted
    expect(ids(v)).toEqual(["card:A", "fact:B", "fact:C", "fact:S", "file:H", "script:E", "skill:D", "task:F"]);
    expect(v.unreachable).toBe(2);
  });

  it("impact follows IN for cites, OUT for blocks, never touched-by", () => {
    const v = deriveView(walkImpact(), filter());
    expect(columns(v)).toEqual({ "task:F": 0, "task:T1": 1, "fact:X": 1, "task:T3": 2 });
    // F cites Y and T2 blocks F run against the rules: neither end is walked to; their edges have an end out of view
    expect(v.edges.map((e) => e.id).sort()).toEqual(["1", "3", "5"]);
    expect(v.unreachable).toBe(0);
  });

  it("a node reachable left and right at the same hop takes the side of the smaller via", () => {
    const v = deriveView(walkF(), filter());
    // file:H: from card:A (right, e8), fact:B (left, e7), fact:C (left, e10) - "card:A" is the smallest ref
    expect(v.nodes.find((n) => n.id === "file:H")).toMatchObject({ column: 2, via: "card:A", viaType: "mentions" });
    const w = walkF();
    w.edges = w.edges.filter((e) => e.id !== "8");
    const u = deriveView(w, filter());
    expect(u.nodes.find((n) => n.id === "file:H")).toMatchObject({ column: -2, via: "fact:B", viaType: "mentions" });
  });

  it("edge ids compare as numbers when two edges join the same two nodes", () => {
    const w: WalkData = { ...walkF(), nodes: [wn("task:F"), wn("card:X")], edges: [we("10", "task:F", "card:X", "links-to"), we("9", "card:X", "task:F", "names")], edgesTotal: 2 };
    const v = deriveView(w, filter());
    // edge 9 (pointing at the focus) beats edge 10, though "10" < "9" by code unit
    expect(v.nodes.find((n) => n.id === "card:X")).toMatchObject({ column: -1, viaType: "mentions" });
  });

  it("staleInView counts visible stale facts only", () => {
    expect(deriveView(walkF(), filter()).staleInView).toBe(3); // B, C, S; G is retired, U not reached
    expect(deriveView(walkF(), filter({ edges: ["mentions"] })).staleInView).toBe(2); // S leaves
    expect(deriveView(walkF(), filter({ nodes: ["fact"] })).staleInView).toBe(0);
    expect(deriveView(walkF(), filter({ freshness: true })).staleInView).toBe(3);
  });

  it("the focus stays in view: its type's row cannot be unchecked", () => {
    const v = deriveView(walkF(), filter({ nodes: ["task"] }));
    expect(ids(v)).toContain("task:F");
    expect(row(v.nodeRows, "task")).toEqual({ type: "task", count: 1, checked: true, disabled: true });
    expect(v.badge.nodes).toBe(v.nodes.length);
  });

  it("depth 1 reaches hop 1 only", () => {
    const v = deriveView(walkF(1), filter());
    expect(ids(v)).toEqual(["card:A", "fact:B", "fact:C", "skill:D", "task:F"]);
    expect(v.unreachable).toBe(0);
  });

  it("a focus outside the walk is a caller bug", () => {
    expect(() => deriveView({ ...walkF(), focus: "task:NOPE" }, filter())).toThrow(RangeError);
  });

  it("badge equals layoutGraph(...).counts totals for the same view", () => {
    const cases: [WalkData, GraphFilter][] = [
      [walkF(), filter()],
      [walkF(1), filter()],
      [walkF(), filter({ nodes: ["fact"] })],
      [walkF(), filter({ edges: ["mentions"] })],
      [walkF(), filter({ nodes: ["task", "card"], edges: ["cites"] })],
      [walkImpact(), filter()],
    ];
    for (const [w, f] of cases) {
      const v = deriveView(w, f);
      const i = input(v);
      const l = layoutGraph(i);
      expect(v.badge.nodes).toBe(i.nodes.length);
      expect(v.badge.edges).toBe(i.edges.length);
      expect(l.counts.nodes.total).toBe(i.nodes.length);
      expect(l.counts.edges.total).toBe(i.edges.length);
      const b = edgeBuckets(i, l);
      expect(Object.values(b).reduce((s, x) => s + x.size, 0)).toBe(i.edges.length);
    }
  });
});

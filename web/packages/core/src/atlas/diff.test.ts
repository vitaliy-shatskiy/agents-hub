import { describe, expect, it } from "vitest";
import { diffSets } from "./diff";
import { rawEdge, rawNode, row, setOf } from "./testing/build";
import { overlayOrigin, probeOrigin } from "./views";

const A = "file:a.md";
const B = "skill:b";
const C = "agent:c";
const D = "hook:d";

describe("diffSets", () => {
  it("then = now -> zero and no marks", () => {
    const s = setOf("landscape", [rawNode(A), rawNode(B, { attrs: [row("parser:skills", { x: 1 })] })], [rawEdge("1", A, "runs", B, { attrs: '{"quiet":true}' })]);
    const d = diffSets(s, s);
    expect(d.nodes).toEqual({ added: 0, removed: 0, changed: 0 });
    expect(d.edges).toEqual({ added: 0, removed: 0, changed: 0 });
    expect(d.nodeMarks.size + d.edgeMarks.size).toBe(0);
    expect(d.union.nodes).toHaveLength(2);
    expect(d.union.edges).toHaveLength(1);
  });

  it("added, removed, changed nodes and added, removed edges counted once each", () => {
    const then = setOf("landscape", [rawNode(A), rawNode(B), rawNode(C)], [rawEdge("1", A, "runs", B), rawEdge("2", B, "names", C)]);
    // the same edge A-runs-B is a new row now (a new id); B is relabelled; C is gone, D is new
    const now = setOf("landscape", [rawNode(A), rawNode(B, { label: "b (renamed)" }), rawNode(D)], [rawEdge("10", A, "runs", B), rawEdge("11", A, "runs", D)]);
    const d = diffSets(then, now);
    expect(d.nodes).toEqual({ added: 1, removed: 1, changed: 1 });
    expect(d.edges).toEqual({ added: 1, removed: 1, changed: 0 });
    expect(Object.fromEntries(d.nodeMarks)).toEqual({ [D]: "added", [C]: "removed", [B]: "changed" });
    expect(d.edgeMarks.get("11")).toBe("added");
    expect(d.edgeMarks.has("10")).toBe(false);
    expect([...d.edgeMarks.values()].filter((m) => m === "removed")).toHaveLength(1);
  });

  it("a line-only edge change is no mark", () => {
    const then = setOf("landscape", [rawNode(A), rawNode(B)], [rawEdge("1", A, "runs", B, { line: 4, attrs: '{"refs":[{"column":"TaskId","soft":false}]}' })]);
    const now = setOf("landscape", [rawNode(A), rawNode(B)], [rawEdge("1", A, "runs", B, { line: 9, attrs: '{"refs":[{"column":"TaskId","soft":false}]}' })]);
    const d = diffSets(then, now);
    expect(d.edgeMarks.size).toBe(0);
    expect(d.edges).toEqual({ added: 0, removed: 0, changed: 0 });
  });

  it("an attribute change marks the node changed; an attribute row's line alone does not", () => {
    const then = setOf("hooks", [rawNode(D, { attrs: [row("parser:settings-hooks", { order: 1 }, "settings.json", 3)] })]);
    const moved = setOf("hooks", [rawNode(D, { attrs: [row("parser:settings-hooks", { order: 1 }, "settings.json", 8)] })]);
    const changed = setOf("hooks", [rawNode(D, { attrs: [row("parser:settings-hooks", { order: 2 }, "settings.json", 3)] })]);
    expect(diffSets(then, moved).nodeMarks.size).toBe(0);
    expect(Object.fromEntries(diffSets(then, changed).nodeMarks)).toEqual({ [D]: "changed" });
    expect(diffSets(then, changed).nodes.changed).toBe(1);
  });

  it("an edge attrs change marks the edge changed", () => {
    const then = setOf("data-model", [rawNode("table:a"), rawNode("table:b")], [rawEdge("1", "table:a", "references", "table:b", { attrs: '{"refs":[{"column":"BId","soft":false}]}' })]);
    const now = setOf("data-model", [rawNode("table:a"), rawNode("table:b")], [rawEdge("1", "table:a", "references", "table:b", { attrs: '{"refs":[{"column":"BId","soft":true}]}' })]);
    const d = diffSets(then, now);
    expect(Object.fromEntries(d.edgeMarks)).toEqual({ "1": "changed" });
    expect(d.edges).toEqual({ added: 0, removed: 0, changed: 1 });
    expect(d.nodeMarks.size).toBe(0);
  });

  it("the overlay origin and the probe's observedAt never mark", () => {
    const then = setOf("deployment", [
      rawNode("file:a.cs", { attrs: [row(overlayOrigin, { lastCommitAt: "2026-10-01", commitDays: ["2026-10-01"] }, "git:repo")] }),
      rawNode("service:hub", { attrs: [row(probeOrigin, { state: "observed", observed: "auto", observedAt: "2026-10-01T10:00:00Z" }, "probe:pc")] }),
    ]);
    const now = setOf("deployment", [
      rawNode("file:a.cs", { attrs: [row(overlayOrigin, { lastCommitAt: "2026-10-09", commitDays: ["2026-10-01", "2026-10-09"] }, "git:repo")] }),
      rawNode("service:hub", { attrs: [row(probeOrigin, { state: "observed", observed: "auto", observedAt: "2026-10-09T10:00:00Z" }, "probe:pc")] }),
    ]);
    expect(diffSets(then, now).nodeMarks.size).toBe(0);
    const observedChanged = setOf("deployment", [rawNode("file:a.cs"), rawNode("service:hub", { attrs: [row(probeOrigin, { state: "observed", observed: "manual", observedAt: "2026-10-09T10:00:00Z" }, "probe:pc")] })]);
    // the overlay row's absence is no change either; the observed value is
    expect(Object.fromEntries(diffSets(then, observedChanged).nodeMarks)).toEqual({ "service:hub": "changed" });
  });

  it("a moved methods[].line alone marks nothing; a method added does", () => {
    const comp = (methods: unknown[]) => rawNode("component:TaskService", { attrs: [row("parser:c4", { kind: "class", methods, methodsTotal: methods.length })] });
    const m = (name: string, line: number) => ({ name, line, rpcs: ["rpc:Add"], tables: [] });
    const then = setOf("project", [comp([m("Add", 10), m("Get", 20)])]);
    expect(diffSets(then, setOf("project", [comp([m("Add", 12), m("Get", 31)])])).nodeMarks.size).toBe(0);
    expect(Object.fromEntries(diffSets(then, setOf("project", [comp([m("Add", 10), m("Get", 20), m("Remove", 40)])])).nodeMarks)).toEqual({ "component:TaskService": "changed" });
  });

  it("union holds both moments; removed items keep their then-data", () => {
    const then = setOf("landscape", [rawNode(A), rawNode(C, { label: "c then" })], [rawEdge("7", A, "names", C, { line: 3 })]);
    const now = setOf("landscape", [rawNode(A), rawNode(D)], [rawEdge("7", A, "runs", D)]);
    const d = diffSets(then, now);
    expect(d.union.nodes.map((n) => n.ref).sort()).toEqual([C, D, A].sort());
    expect(d.union.nodes.find((n) => n.ref === C)?.label).toBe("c then");
    expect(d.union.edges).toHaveLength(2);
    const removed = d.union.edges.find((e) => e.to === C);
    expect(removed).toMatchObject({ from: A, kind: "names", line: 3 });
    // the removed edge's id clashes with a live one: the union gives it its own id
    expect(removed?.id).not.toBe("7");
    expect(d.edgeMarks.get(removed?.id as string)).toBe("removed");
    expect(d.edgeMarks.get("7")).toBe("added");
    expect(d.union.view).toBe("landscape");
    expect(d.union.asOf).toBe(now.asOf);
  });

  it("banner numbers = the sizes of the mark maps", () => {
    const then = setOf("landscape", [rawNode(A), rawNode(B), rawNode(C)], [rawEdge("1", A, "runs", B), rawEdge("2", B, "runs", C, { attrs: '{"x":1}' }), rawEdge("3", A, "names", C)]);
    const now = setOf("landscape", [rawNode(A), rawNode(B, { label: "B" }), rawNode(D)], [rawEdge("1", A, "runs", B), rawEdge("4", A, "runs", D)]);
    const d = diffSets(then, now);
    expect(d.nodes.added + d.nodes.removed + d.nodes.changed).toBe(d.nodeMarks.size);
    expect(d.edges.added + d.edges.removed + d.edges.changed).toBe(d.edgeMarks.size);
    expect(d.nodeMarks.size).toBe(3);
    expect(d.edgeMarks.size).toBe(3);
  });

  it("two views never mix: a diff of two views is refused", () => {
    expect(() => diffSets(setOf("landscape", []), setOf("hooks", []))).toThrow(RangeError);
  });
});

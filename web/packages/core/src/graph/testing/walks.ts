import type { WalkData, WalkEdge, WalkNode } from "../view";

/** A walk node from its ref ("kind:key"); label = key. */
export function wn(ref: string, o: Partial<WalkNode> = {}): WalkNode {
  const i = ref.indexOf(":");
  const kind = ref.slice(0, i);
  const key = ref.slice(i + 1);
  return { ref, kind, key, label: key, work: false, unresolved: false, fact: null, task: null, ...o };
}

export function we(id: string, from: string, to: string, kind: string, o: Partial<WalkEdge> = {}): WalkEdge {
  return { id, from, to, kind, origin: "parser:test", sourcePath: null, confidence: 1, work: false, ...o };
}

const fact = (stale: boolean, retired = false) => ({ stale, retired, staleReason: stale ? "source changed" : null });
const everyKindBoth: WalkData["rules"] = ["cites", "links-to", "holds", "runs", "names", "references", "implements", "relates", "blocks"].map((kind) => ({
  kind,
  direction: "BOTH" as const,
}));

/**
 * A neighbourhood walk of depth 2 around task:F (hand-checked BFS):
 * hop 1 - card:A (right, e1), skill:D (right, e4), fact:B and fact:C (left, e2 and e3 point at the focus);
 * hop 2 - fact:G, card-ref:Z (via card:A), script:E, fact:S (via skill:D), file:H (reached from card:A by e8, fact:B by e7 and
 * fact:C by e10: the smallest via is card:A, so the right side). fact:U is a walk node no edge reaches.
 * Stale facts: B, C, S, U; G is retired. Mentions edges: e4, e7, e8, e9, e13 - skill:D, script:E and fact:S are reached only
 * through them.
 */
export function walkF(depth = 2): WalkData {
  return {
    focus: "task:F",
    mode: "neighbourhood",
    depth,
    nodes: [
      wn("task:F", { task: { code: "F", title: "Focus task", status: "open", project: "DM", colourSlot: 1 } }),
      wn("card:A"),
      wn("fact:B", { fact: fact(true) }),
      wn("fact:C", { fact: fact(true) }),
      wn("skill:D"),
      wn("script:E"),
      wn("fact:G", { fact: fact(false, true) }),
      wn("file:H"),
      wn("card-ref:Z", { unresolved: true }),
      wn("fact:S", { fact: fact(true) }),
      wn("fact:U", { fact: fact(true) }),
    ],
    edges: [
      we("1", "task:F", "card:A", "links-to"),
      we("2", "fact:B", "task:F", "cites"),
      we("3", "fact:C", "task:F", "cites"),
      we("4", "task:F", "skill:D", "names"),
      we("5", "skill:D", "script:E", "runs"),
      we("6", "card:A", "fact:G", "holds"),
      we("7", "fact:B", "file:H", "names"),
      we("8", "card:A", "file:H", "names", { origin: "agent" }),
      we("9", "skill:D", "card:A", "names"),
      we("10", "fact:C", "file:H", "cites"),
      we("12", "card:A", "card-ref:Z", "links-to"),
      we("13", "skill:D", "fact:S", "names"),
    ],
    rules: everyKindBoth,
    nodesCapped: false,
    edgesTotal: 12,
    edgesCapped: false,
  };
}

/** T2 blocks F and F cites Y run against the impact rules, so T2 and Y are never reached. */
export function walkImpact(): WalkData {
  return {
    focus: "task:F",
    mode: "impact",
    depth: 2,
    nodes: [wn("task:F"), wn("task:T1"), wn("task:T2"), wn("task:T3"), wn("fact:X"), wn("file:Y")],
    edges: [we("1", "task:F", "task:T1", "blocks"), we("2", "task:T2", "task:F", "blocks"), we("3", "fact:X", "task:F", "cites"), we("4", "task:F", "file:Y", "cites"), we("5", "task:T1", "task:T3", "blocks")],
    rules: [
      { kind: "cites", direction: "IN" },
      { kind: "blocks", direction: "OUT" },
    ],
    nodesCapped: false,
    edgesTotal: 5,
    edgesCapped: false,
  };
}

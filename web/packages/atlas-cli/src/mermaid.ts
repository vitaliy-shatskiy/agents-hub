/** Caps that keep the Mermaid text readable; past them each group is drawn as one pile box. */
export const mermaidNodes = 40;
export const mermaidEdges = 60;

/** A label inside `["..."]`: Mermaid's entity codes for the characters that would end or break it. */
export function label(s: string): string {
  return s
    .replace(/[\r\n]+/g, " ")
    .replace(/&/g, "#amp;")
    .replace(/"/g, "#quot;")
    .replace(/</g, "#lt;")
    .replace(/>/g, "#gt;");
}

/** A message or note text of a sequence diagram (no brackets around it): also `;` and `:` would end it. */
export function seqText(s: string): string {
  return label(s)
    .replace(/;/g, "#59;")
    .replace(/#(?![a-z]+;|\d+;)/g, "#35;");
}

export interface FlowGroup {
  id: string;
  title: string;
  planned: boolean;
}
export interface FlowNode {
  id: string;
  group: string | null;
  label: string;
  planned: boolean;
}
export interface FlowEdge {
  from: string;
  to: string;
  label: string;
  planned: boolean;
}
export interface Flow {
  text: string;
  drawn: { nodes: number; edges: number; piles: boolean; edgesLeft: number; groupsLeft: number };
}

/**
 * Within the caps every node sits in its group's subgraph; over the node cap, one box per group with edges summed per
 * kind.
 */
export function flowchart(direction: "LR" | "TB", groups: readonly FlowGroup[], nodes: readonly FlowNode[], edges: readonly FlowEdge[]): Flow {
  const out: string[] = [`flowchart ${direction}`, "  classDef planned stroke-dasharray: 5 5"];
  if (nodes.length <= mermaidNodes) {
    const ids = new Map(nodes.map((n, i) => [n.id, `n${i}`]));
    const inGroup = new Map<string | null, FlowNode[]>();
    for (const n of nodes) (inGroup.get(n.group) ?? inGroup.set(n.group, []).get(n.group)!).push(n);
    const box = (n: FlowNode, pad: string) => `${pad}${ids.get(n.id)}["${label(n.label)}"]${n.planned ? ":::planned" : ""}`;
    groups.forEach((g, i) => {
      const members = inGroup.get(g.id);
      if (!members) return;
      out.push(`  subgraph g${i}["${label(g.title)}"]`);
      for (const n of members) out.push(box(n, "    "));
      out.push("  end");
      if (g.planned) out.push(`  class g${i} planned`);
    });
    for (const n of inGroup.get(null) ?? []) out.push(box(n, "  "));
    const shown = edges.filter((e) => ids.has(e.from) && ids.has(e.to));
    const drawn = shown.slice(0, mermaidEdges);
    for (const e of drawn) out.push(`  ${ids.get(e.from)} ${e.planned ? "-.->" : "-->"}|${label(e.label)}| ${ids.get(e.to)}`);
    return { text: out.join("\n") + "\n", drawn: { nodes: nodes.length, edges: drawn.length, piles: false, edgesLeft: shown.length - drawn.length, groupsLeft: 0 } };
  }
  const count = new Map<string | null, number>();
  for (const n of nodes) count.set(n.group, (count.get(n.group) ?? 0) + 1);
  const used = groups.filter((g) => count.has(g.id));
  const kept = used.length > mermaidNodes ? used.slice(0, mermaidNodes - 1) : used;
  const keptIds = new Set(kept.map((g) => g.id));
  const pileOf = new Map<string, string>();
  for (const n of nodes) pileOf.set(n.id, n.group !== null && keptIds.has(n.group) ? n.group : "~others");
  const pileId = new Map<string, string>(kept.map((g, i) => [g.id, `p${i}`]));
  kept.forEach((g, i) => out.push(`  p${i}["${label(g.title)} · ${count.get(g.id)}"]${g.planned ? ":::planned" : ""}`));
  const others = nodes.length - kept.reduce((s, g) => s + (count.get(g.id) ?? 0), 0);
  if (others > 0) {
    pileId.set("~others", "px");
    out.push(`  px["others · ${others}"]`);
  }
  const lines = new Map<string, number>();
  for (const e of edges) {
    const a = pileOf.get(e.from);
    const b = pileOf.get(e.to);
    if (a === undefined || b === undefined) continue;
    const k = `${a}\u0000${b}\u0000${e.label}`;
    lines.set(k, (lines.get(k) ?? 0) + 1);
  }
  const all = [...lines.entries()].sort((x, y) => y[1] - x[1]);
  const drawn = all.slice(0, mermaidEdges);
  for (const [k, n] of drawn) {
    const [a, b, kind] = k.split("\u0000") as [string, string, string];
    out.push(`  ${pileId.get(a)} -->|${label(`${kind} ${n}`)}| ${pileId.get(b)}`);
  }
  return {
    text: out.join("\n") + "\n",
    drawn: { nodes: kept.length + (others > 0 ? 1 : 0), edges: drawn.length, piles: true, edgesLeft: all.length - drawn.length, groupsLeft: used.length - kept.length },
  };
}

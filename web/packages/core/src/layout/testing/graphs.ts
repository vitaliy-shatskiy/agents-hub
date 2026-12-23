import type { EdgeOrigin, GraphLayoutInput, GraphMode, Id, LayoutEdgeIn, LayoutNodeIn, Line, ZoomLevel } from "../types";

export const TYPES = ["task", "fact", "card", "rule", "skill", "agent", "hook", "script", "config", "mcp", "project", "repo", "worktree", "session", "doc", "code"] as const;
export const EDGE_TYPES = ["links", "mentions", "cites", "blocks", "runs", "part-of", "touched-by"] as const;
const ORIGINS: readonly EdgeOrigin[] = ["file", "user", "commit"];

export const FOCUS = "f:0";

/** The fields every fixture shares: 2560 x 1440, near, no pile open, cap 200. */
export function base(mode: GraphMode = "neighbourhood"): Omit<GraphLayoutInput, "nodes" | "edges" | "focus"> {
  return { mode, typeOrder: TYPES, edgeTypeOrder: EDGE_TYPES, viewport: { width: 2560, height: 1440 }, zoom: "near", openPiles: {}, edgeCap: 200 };
}

export function node(id: Id, column: number, o: Partial<LayoutNodeIn> = {}): LayoutNodeIn {
  return { id, type: "task", name: id, column, via: column === 0 ? null : FOCUS, viaType: column === 0 ? null : "links", degree: 1, ...o };
}

export function edge(id: Id, from: Id, to: Id, o: Partial<LayoutEdgeIn> = {}): LayoutEdgeIn {
  return { id, from, to, type: "links", origin: "file", ...o };
}

/** Sets every node's degree to its edges in view. */
export function withDegrees(i: GraphLayoutInput): GraphLayoutInput {
  const d = new Map<Id, number>();
  for (const e of i.edges) {
    d.set(e.from, (d.get(e.from) ?? 0) + 1);
    if (e.to !== e.from) d.set(e.to, (d.get(e.to) ?? 0) + 1);
  }
  return { ...i, nodes: i.nodes.map((n) => ({ ...n, degree: d.get(n.id) ?? 0 })) };
}

const pad = (i: number) => String(i).padStart(3, "0");

/** The focus and n neighbours, alternating right (focus -> n) and left (n -> focus). */
export function star(n: number): GraphLayoutInput {
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (let i = 0; i < n; i++) {
    const id = `s:${pad(i)}`;
    const right = i % 2 === 0;
    nodes.push(node(id, right ? 1 : -1, { type: TYPES[i % 4] as string, name: `n${pad(i)}` }));
    edges.push(right ? edge(`e:${pad(i)}`, FOCUS, id) : edge(`e:${pad(i)}`, id, FOCUS, { type: "cites" }));
  }
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/** One node per column on both sides, each linked to the one nearer the focus. */
export function chain(depth: number): GraphLayoutInput {
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (const side of [1, -1])
    for (let h = 1; h <= depth; h++) {
      const id = `c:${side * h}`;
      const via = h === 1 ? FOCUS : `c:${side * (h - 1)}`;
      nodes.push(node(id, side * h, { via, type: TYPES[h] as string }));
      edges.push(side > 0 ? edge(`e:${side * h}`, via, id) : edge(`e:${side * h}`, id, via));
    }
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/** k columns of `per` nodes (right 1..3, then left -1..-3); each node hangs off the (i mod n)-th node of the column before. */
export function fan(k: number, per: number): GraphLayoutInput {
  const cols = [1, 2, 3, -1, -2, -3].slice(0, k);
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (const c of cols) {
    const inner = c > 0 ? c - 1 : c + 1;
    for (let i = 0; i < per; i++) {
      const id = `n:${c}:${pad(i)}`;
      const via = inner === 0 ? FOCUS : `n:${inner}:${pad(i % per)}`;
      const viaType = EDGE_TYPES[i % 3] as string;
      nodes.push(node(id, c, { via, viaType, type: TYPES[i % 5] as string, name: `${String.fromCharCode(97 + ((i * 7) % 26))}${pad(i)}` }));
      edges.push(c > 0 ? edge(`e:${c}:${pad(i)}`, via, id, { type: viaType }) : edge(`e:${c}:${pad(i)}`, id, via, { type: viaType }));
    }
  }
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/** Column 1 holds five nodes joined by nested and touching brackets. */
export function brackets(): GraphLayoutInput {
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (let i = 0; i < 5; i++) {
    nodes.push(node(`b:${i}`, 1, { name: `b${i}` }));
    edges.push(edge(`e:f${i}`, FOCUS, `b:${i}`));
  }
  for (const [a, b] of [
    [0, 1],
    [1, 2],
    [0, 2],
    [2, 4],
    [3, 4],
    [0, 4],
  ] as const)
    edges.push(edge(`e:b${a}${b}`, `b:${a}`, `b:${b}`, { type: "mentions" }));
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/** Path mode: path k has `lengths[k]` steps (path 0 the shortest), plus one edge on no path. */
export function pathOf(lengths: readonly number[]): GraphLayoutInput {
  const L = Math.max(...lengths);
  const from = "p:from";
  const to = "p:to";
  const nodes: LayoutNodeIn[] = [node(from, 0, { via: null, viaType: null }), node(to, L, { via: null, viaType: null })];
  const edges: LayoutEdgeIn[] = [];
  lengths.forEach((len, k) => {
    const ids = [from];
    for (let c = 1; c < len; c++) {
      const id = `p:${k}:${c}`;
      nodes.push(node(id, c, { row: k, via: ids[ids.length - 1] as Id }));
      ids.push(id);
    }
    ids.push(to);
    for (let s = 0; s + 1 < ids.length; s++) edges.push(edge(`e:${k}:${s}`, ids[s] as Id, ids[s + 1] as Id, { onPath: k as 0 | 1 | 2, type: s % 2 ? "blocks" : "links" }));
  });
  const a = nodes[2];
  const b = nodes[nodes.length - 1];
  if (a && b && a.id !== b.id) edges.push(edge("e:off", a.id, b.id, { type: "mentions" }));
  return withDegrees({ ...base("path"), focus: from, target: to, nodes, edges });
}

/** A focus and 400 neighbours of 8 types in column 1. */
export function piled401(o: { open?: number } = {}): GraphLayoutInput {
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  for (let i = 0; i < 400; i++) {
    const id = `q:${pad(i)}`;
    nodes.push(node(id, 1, { type: TYPES[i % 8] as string, name: `q${pad(i)}` }));
    edges.push(edge(`e:${pad(i)}`, FOCUS, id));
  }
  const openPiles: Record<Id, number> = {};
  for (let k = 0; k < (o.open ?? 0); k++) openPiles[`pile:1:${TYPES[k] as string}`] = 12;
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges, openPiles });
}

/** Three lines of 3, 4 and 5 parallel edges from the focus, cap `cap`. */
export function capped(cap: number): GraphLayoutInput {
  const nodes = [node(FOCUS, 0)];
  const edges: LayoutEdgeIn[] = [];
  [3, 4, 5].forEach((count, k) => {
    nodes.push(node(`k:${k}`, 1));
    for (let j = 0; j < count; j++) edges.push(edge(`e:${k}:${j}`, FOCUS, `k:${k}`));
  });
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges, edgeCap: cap });
}

/** Two nodes each side and edges across the focus (jumps), one of them to a node two columns away. */
export function jumpsAcross(): GraphLayoutInput {
  const nodes = [node(FOCUS, 0), node("l:1", -1), node("l:2", -1), node("r:1", 1), node("r:2", 1), node("r:3", 2, { via: "r:1" })];
  const edges = [
    edge("e:l1", "l:1", FOCUS),
    edge("e:l2", "l:2", FOCUS),
    edge("e:r1", FOCUS, "r:1"),
    edge("e:r2", FOCUS, "r:2"),
    edge("e:r3", "r:1", "r:3"),
    edge("e:j1", "l:1", "r:1", { type: "blocks" }),
    edge("e:j2", "l:2", "r:3", { type: "cites" }),
    edge("e:j3", "r:2", "l:1"),
  ];
  return withDegrees({ ...base(), focus: FOCUS, nodes, edges });
}

/** mulberry32: a seeded generator, same seed same sequence. */
export function mulberry32(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** The same input with its node and edge arrays in another order. */
export function shuffle(i: GraphLayoutInput, seed: number): GraphLayoutInput {
  const rnd = mulberry32(seed);
  const mix = <T>(xs: readonly T[]): T[] => {
    const a = [...xs];
    for (let k = a.length - 1; k > 0; k--) {
      const j = Math.floor(rnd() * (k + 1));
      [a[k], a[j]] = [a[j] as T, a[k] as T];
    }
    return a;
  };
  return { ...i, nodes: mix(i.nodes), edges: mix(i.edges) };
}

const UNICODE = ["é", "Z", "a", "日本", "ß", "Ω", "z", "\u{1F600}", "Ä", "_", "0", "ё"];

export interface GenerateOptions {
  nodes: number;
  density?: number;
  mode: GraphMode;
  depth: number;
  zoom?: ZoomLevel;
  width?: number;
  open?: number;
  cap?: number;
  unicodeNames?: boolean;
}

/** A valid input from a seed: a BFS-shaped walk (or up to three paths) plus `density` x nodes extra edges. */
export function generate(seed: number, p: GenerateOptions): GraphLayoutInput {
  const rnd = mulberry32(seed);
  const int = (n: number) => Math.floor(rnd() * n);
  const pick = <T>(xs: readonly T[]): T => xs[int(xs.length)] as T;
  const types = TYPES.slice(0, 8);
  const name = (i: number) => (p.unicodeNames ? `${pick(UNICODE)}${pick(UNICODE)}${i}` : `n${int(1000)}`);
  const nodes: LayoutNodeIn[] = [];
  const edges: LayoutEdgeIn[] = [];
  const addEdge = (from: Id, to: Id, o: Partial<LayoutEdgeIn> = {}) => edges.push({ id: `e:${edges.length}`, from, to, type: pick(EDGE_TYPES), origin: pick(ORIGINS), ...(rnd() < 0.1 ? { planned: true } : {}), ...o });
  const n = Math.max(1, Math.floor(p.nodes));
  let focus = FOCUS;
  let target: Id | undefined;
  if (p.mode === "path") {
    const L = Math.min(6, Math.max(1, p.depth + int(3)));
    const count = L === 1 ? 1 : 1 + int(3);
    const lens: number[] = [];
    for (let k = 0; k < count; k++) lens.push(k === 0 ? 1 + int(L) : 2 + int(L - 1));
    lens.sort((a, b) => a - b);
    lens[lens.length - 1] = L;
    if (lens[0] === 1 && lens.length > 1 && lens[1] === 1) lens[1] = 2;
    focus = "p:from";
    target = "p:to";
    nodes.push({ id: focus, type: pick(types), name: name(0), column: 0, row: 0, via: null, viaType: null, degree: 0 });
    nodes.push({ id: target, type: pick(types), name: name(1), column: L, row: 0, via: null, viaType: null, degree: 0 });
    lens.forEach((len, k) => {
      const ids: Id[] = [focus];
      for (let c = 1; c < len; c++) {
        const id = `p:${k}:${c}`;
        nodes.push({ id, type: pick(types), name: name(nodes.length), column: c, row: k, via: ids[ids.length - 1] as Id, viaType: pick(EDGE_TYPES), degree: 0 });
        ids.push(id);
      }
      ids.push(target as Id);
      for (let s = 0; s + 1 < ids.length; s++) {
        const [a, b] = rnd() < 0.5 ? [ids[s], ids[s + 1]] : [ids[s + 1], ids[s]];
        addEdge(a as Id, b as Id, { onPath: k as 0 | 1 | 2 });
        if (rnd() < 0.2) addEdge(a as Id, b as Id, { onPath: k as 0 | 1 | 2 });
      }
    });
  } else {
    const maxCol = p.mode === "neighbourhood" ? Math.min(3, p.depth) : Math.min(4, p.depth);
    nodes.push({ id: focus, type: pick(types), name: name(0), column: 0, via: null, viaType: null, degree: 0 });
    const bySide = new Map<number, Id[]>([[0, [focus]]]);
    for (let i = 1; i < n; i++) {
      const side = p.mode === "neighbourhood" && rnd() < 0.5 ? -1 : 1;
      let deepest = 0;
      while (deepest < maxCol && bySide.has(side * (deepest + 1))) deepest++;
      const hop = 1 + int(Math.min(maxCol, deepest + 1));
      const column = side * hop;
      const via = pick(bySide.get(side * (hop - 1)) as Id[]);
      const viaType = pick(EDGE_TYPES);
      const id = `n:${i}`;
      nodes.push({ id, type: pick(types), name: name(i), column, via, viaType, degree: 0, ...(rnd() < 0.05 ? { planned: true } : {}) });
      bySide.set(column, [...(bySide.get(column) ?? []), id]);
      if (rnd() < 0.5) addEdge(via, id, { type: viaType });
      else addEdge(id, via, { type: viaType });
    }
  }
  const extra = Math.floor((p.density ?? 1) * nodes.length);
  for (let k = 0; k < extra; k++) {
    const a = pick(nodes).id;
    const b = rnd() < 0.02 ? a : pick(nodes).id;
    addEdge(a, b);
  }
  const zoom = p.zoom ?? "near";
  const openPiles: Record<Id, number> = {};
  if (p.mode !== "path" && nodes.length - 1 > 150 && zoom === "near" && (p.open ?? 0) > 0) {
    const piles = [...new Set(nodes.filter((x) => x.id !== focus).map((x) => `pile:${x.column}:${x.type}`))].sort();
    for (let k = 0; k < (p.open ?? 0) && piles.length > 0; k++) openPiles[piles.splice(int(piles.length), 1)[0] as Id] = 12 * (1 + int(3));
  }
  const input: GraphLayoutInput = {
    ...base(p.mode),
    focus,
    ...(target === undefined ? {} : { target }),
    nodes,
    edges,
    zoom,
    viewport: { width: p.width ?? 2560, height: 1440 },
    openPiles,
    edgeCap: p.cap ?? 200,
  };
  return withDegrees(input);
}

/** A plate measure for tests: 12 px of padding and icon, 7 px a character. */
export const plateStub = (line: Line): { text: string; width: number } => {
  const text = line.ids.length > 1 && line.type === "mixed" ? `${line.ids.length} edges` : line.type;
  return { text, width: 12 + 7 * text.length };
};

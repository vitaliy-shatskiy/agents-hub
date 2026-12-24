import { sizeOf, placeColumns } from "./coords";
import { edgeCounts, nodeCounts } from "./counts";
import { cull, type Placed } from "./cull";
import { classify, rowOf } from "./layer";
import { orderColumns } from "./order";
import { assignLanes } from "./lanes";
import { preLines, routeLines } from "./route";
import { placeRows } from "./rows";
import { defaultMetrics, type GraphLayout, type GraphLayoutInput, type Id, type LayoutMetrics, type LayoutNodeIn, type PlacedGroup, type PlacedNode, type ZoomLevel } from "./types";

export const metricsOf = (input: Pick<GraphLayoutInput, "metrics">): LayoutMetrics => ({
  ...defaultMetrics,
  ...input.metrics,
  topK: { ...defaultMetrics.topK, ...input.metrics?.topK },
});

/** Everything that may not move when the selection changes. */
export function layoutGraph(input: GraphLayoutInput): GraphLayout {
  const m = metricsOf(input);
  const { columns, edgeClass } = classify(input);
  const order = orderColumns(input, columns);
  const byId = new Map<Id, LayoutNodeIn>();
  for (const n of input.nodes) byId.set(n.id, n);
  const c = cull(input, order, m);
  const rows = placeRows(
    c.columnsOf,
    c.groups.map((g) => ({ id: g.id, members: g.members })),
    input.mode,
    m,
    0,
    (id) => rowOf(byId.get(id) as LayoutNodeIn),
  );
  const { pre, inside, offPath } = preLines(input, c, edgeClass);
  const keys = [...c.columnsOf.keys()].sort((a, b) => a - b);
  const col = (id: Id) => (c.placed.get(id) as Placed).column;
  const ctx = { mode: input.mode, columns: keys, col, from: input.focus, to: input.target };
  const gaps = assignLanes(pre, rows.y, m, ctx);
  const { x, compact, width } = placeColumns(gaps, keys, input.viewport, m);
  const size = sizeOf(m, compact);
  const y = new Map<Id, number>();
  for (const k of keys) for (const id of c.columnsOf.get(k) as Id[]) y.set(id, (rows.y.get(id) as number) + size.margin);
  const height = 2 * size.margin + Math.max(0, rows.rows - 1) * m.rowPitch + m.nodeH;
  const groups: PlacedGroup[] = c.groups.map((g) => {
    const r = rows.groupRows.get(g.id) as { y: number; h: number; titleY: number };
    const gx = x.get(g.column) as number;
    return {
      id: g.id,
      box: { x: gx - m.groupPad, y: r.y + size.margin, w: size.nodeW + 2 * m.groupPad, h: r.h },
      titleBox: { x: gx, y: r.titleY + size.margin, w: size.nodeW, h: m.groupTitleH },
      type: g.type,
      count: g.total,
      band: 0,
    };
  });
  let minTop = Number.POSITIVE_INFINITY;
  let maxBottom = 0;
  for (const v of y.values()) {
    minTop = Math.min(minTop, v);
    maxBottom = Math.max(maxBottom, v + m.nodeH);
  }
  for (const g of groups) {
    minTop = Math.min(minTop, g.box.y, g.titleBox.y);
    maxBottom = Math.max(maxBottom, g.box.y + g.box.h);
  }
  const kindOf = (id: Id) => (c.placed.get(id) as Placed).kind;
  const routed = routeLines(pre, gaps, y, x, size.nodeW, input, m, { ...ctx, height, nodeH: m.nodeH, kindOf, tops: { min: minTop, max: maxBottom } });
  const nodes: PlacedNode[] = [];
  for (const k of keys)
    for (const id of c.columnsOf.get(k) as Id[]) nodes.push(placedNode(input, id, c.placed.get(id) as Placed, { x: x.get(k) as number, y: y.get(id) as number, w: size.nodeW, h: m.nodeH }, byId, routed.ports.get(id) ?? []));
  return {
    width,
    height,
    compact,
    level: input.zoom,
    nodes,
    groups,
    lines: routed.lines,
    jumps: routed.jumps,
    counts: { nodes: nodeCounts(input, c), edges: edgeCounts(input, c, routed.lines, routed.jumps, inside, offPath) },
    edgeTypeOrder: [...input.edgeTypeOrder],
    labelH: m.labelH,
  };
}
export function placedNode(input: GraphLayoutInput, id: Id, p: Placed, box: PlacedNode["box"], byId: Map<Id, LayoutNodeIn>, ports: readonly number[] = []): PlacedNode {
  const n = p.kind === "node" ? byId.get(id) : undefined;
  return {
    id,
    kind: p.kind,
    box,
    column: p.column,
    type: p.type,
    current: id === input.focus,
    ...(p.members ? { count: p.members.length, members: p.members } : {}),
    ...(p.group !== undefined ? { group: p.group } : {}),
    ports,
    ...(n?.planned !== undefined ? { planned: n.planned } : {}),
  };
}

/** The widest level that fits the viewport (near, then middle, then far). */
export function fitLevel(input: Omit<GraphLayoutInput, "zoom">): ZoomLevel {
  for (const zoom of ["near", "middle"] as const) {
    const l = layoutGraph({ ...input, zoom });
    if (l.width <= input.viewport.width && l.height <= input.viewport.height) return zoom;
  }
  return "far";
}

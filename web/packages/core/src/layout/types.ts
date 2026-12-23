/** The layout engine's public contract (spec D103): a pure function of its input, no DOM, integers only. */

export type Id = string; // a node ref "task:DEMO-12"; engine-made ids: "pile:<col>:<type>", "more:<col>:<type>", "stack:<col>"
export interface Box {
  x: number;
  y: number;
  w: number;
  h: number;
} // whole px, top-left
export type Point = readonly [x: number, y: number];
export type GraphMode = "neighbourhood" | "impact" | "path";
export type ZoomLevel = "far" | "middle" | "near";
export type EdgeOrigin = "file" | "user" | "commit";
export type DiffMark = "added" | "removed" | "changed"; // set only in diff mode

export interface LayoutNodeIn {
  id: Id;
  type: string; // display type key, ordered by `typeOrder`
  name: string; // ordering key, compared by UTF-16 code unit
  column: number; // neighbourhood -depth..depth (0 = focus), impact 0..depth, path 0..L
  row?: number; // path mode only: the path index 0..2 (the ends: 0)
  via: Id | null; // the node it was reached from; null for the focus and the path ends
  viaType: string | null; // edge type of that step
  degree: number; // edges in view (semantic zoom ranks by it)
  planned?: boolean;
}
export interface LayoutEdgeIn {
  id: Id;
  from: Id;
  to: Id;
  type: string;
  origin: EdgeOrigin;
  planned?: boolean;
  onPath?: 0 | 1 | 2;
}

export interface LayoutMetrics {
  nodeW: number;
  nodeWCompact: number;
  nodeH: number;
  gap: number;
  gapCompact: number;
  margin: number;
  marginCompact: number;
  rowPitch: number;
  busOffset: number; // the first lane, this far from the face of the column nearer the focus
  lane: number;
  entryMin: number;
  bracketLabelRoom: number; // room after the last lane of a margin that holds brackets: a bracket's plate (4 px outside its lane) fits when at most this minus 4 wide
  jumpEntry: number; // a jump leaves and enters this far above (over the top) or below (under) the node's centre
  labelH: number;
  labelClear: number;
  groupPad: number;
  groupTitleH: number;
  pileOver: number;
  pileStep: number;
  topK: { far: number; middle: number };
}
export const defaultMetrics: LayoutMetrics = {
  nodeW: 200,
  nodeWCompact: 168,
  nodeH: 52,
  gap: 152,
  gapCompact: 132, // compact column step: at least 168 + 132
  margin: 72,
  marginCompact: 40,
  rowPitch: 64,
  busOffset: 16,
  lane: 8,
  entryMin: 24,
  jumpEntry: 20,
  bracketLabelRoom: 96,
  labelH: 20,
  labelClear: 8,
  groupPad: 24,
  groupTitleH: 20,
  pileOver: 150,
  pileStep: 12,
  topK: { far: 3, middle: 8 },
};

/**
 * How the one cap counts and ranks. `unit` edges: the kept lines' edges stay within `edgeCap`; lines: at most `edgeCap`
 * lines. `ends` nodes: only lines between plain nodes are capped; all: any. Jumps and quiet lines never. `rank`: focus
 * or edge count, marked lines first with `diffFirst`.
 */
export interface CapRule {
  unit: "edges" | "lines";
  ends: "nodes" | "all";
  rank: "focus" | "edgeCount";
  diffFirst?: boolean;
}
export const defaultCap: CapRule = { unit: "edges", ends: "nodes", rank: "focus" };

export interface GraphLayoutInput {
  mode: GraphMode;
  focus: Id; // path mode: the "from" end
  target?: Id; // path mode: the "to" end
  nodes: readonly LayoutNodeIn[]; // the nodes in view (focus included), after the node-type filter
  edges: readonly LayoutEdgeIn[]; // edges whose two ends are in `nodes`
  typeOrder: readonly string[]; // node types in filter order
  edgeTypeOrder: readonly string[]; // the 7 edge types in the design's order
  viewport: { width: number; height: number }; // the canvas's inner size
  zoom: ZoomLevel;
  openPiles: Readonly<Record<Id, number>>; // opened pile id -> members shown (12, 24, ...)
  edgeCap: number; // under the default `cap`: edges (not lines) drawn one by one; lines with a pile or stack end are never capped
  cap?: CapRule; // unset = `defaultCap`
  metrics?: Partial<LayoutMetrics>;
}

export interface PlacedNode {
  id: Id;
  kind: "node" | "pile" | "stack";
  box: Box;
  column: number;
  type: string;
  current: boolean;
  count?: number;
  members?: readonly Id[]; // members: every node in view a pile or stack stands for
  group?: Id;
  ports: readonly number[];
  planned?: boolean; // passed through from LayoutNodeIn.planned
  diff?: DiffMark;
  heat?: 1 | 2 | 3 | 4 | 5;
  flag?: number; // band layouts only
  table?: { columns: readonly string[]; more: number }; // entity tables: the shown columns and the "+N more" count
}
export interface PlacedGroup {
  id: Id;
  box: Box;
  titleBox: Box;
  type: string;
  count: number;
  band: number; // 0 for an opened pile in the graph layout
  planned?: boolean;
  parent?: Id; // band layouts only
}
export interface Line {
  id: Id;
  ids: readonly Id[];
  a: Id;
  b: Id;
  type: string;
  kind: "bus" | "bracket" | "row" | "jump";
  points: readonly Point[];
  headA: boolean;
  headB: boolean;
  towardFocus: boolean;
  planned: boolean;
  origin: EdgeOrigin;
  capped: boolean;
  onPath?: 0 | 1 | 2;
  zone: { from: Point; to: Point } | null; // ids: the input edges it carries; zone: the run a label may sit on
  diff?: DiffMark;
  quiet?: boolean; // band layouts only
}
export interface Counts {
  nodes: { total: number; drawn: number; piled: number; stacked: number; piles: number; byType: Readonly<Record<string, number>> };
  edges: {
    total: number;
    lines: number; // lines: drawn lines in the base picture
    drawn: number;
    aggregated: number;
    held: { jump: number; inside: number; cap: number; offPath: number; quiet: number }; // every unit is one input edge; quiet: band layouts only
  };
}
export interface GraphLayout {
  width: number;
  height: number;
  compact: boolean;
  level: ZoomLevel;
  nodes: readonly PlacedNode[];
  groups: readonly PlacedGroup[];
  lines: readonly Line[];
  jumps: readonly Line[];
  counts: Counts;
  edgeTypeOrder: readonly string[]; // the input's: labels rank by it (a mixed line after every typed one)
  labelH: number; // the plate height labels are placed with (metrics.labelH)
  labelAggregated?: boolean; // labels on every aggregated line too (bands)
  labelPack?: boolean; // pack plates from the zone's start (bands)
  selectLines?: readonly Line[]; // drawn only while an end is selected; counted by their base line
  corridorCrowded?: boolean; // a selection corridor found no free height and rides another run (bands)
  zoneGrowthCapped?: boolean; // zone growth hit its round cap
}

export type Tone = "strong" | "dimmed" | "selected";
export interface PlacedLabel {
  line: Id;
  box: Box;
  text: string;
  icon: EdgeOrigin;
  tip?: string; // the plate's tooltip; unset = none
  tone?: Tone; // the plate's own tone; unset = its line's
} // text: exactly what the renderer prints
/** The caller's measure of a line's label: the text it will print and the whole plate's width in px (padding, icon, text; an integer); `tip` = the plate's tooltip. */
export type PlateOf = (line: Line) => { text: string; width: number; tip?: string };
export interface SelectedLayout {
  lines: readonly (Line & { tone: Tone })[];
  labels: readonly PlacedLabel[];
  dropped: number;
  counts: Counts;
}

/** Internal: the class of an input edge by the columns of its ends (stage 1); a Path-mode edge on no path has none. */
export type EdgeClass = "bracket" | "bus" | "row" | "jump";

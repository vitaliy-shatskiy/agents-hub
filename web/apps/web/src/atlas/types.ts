import type { ComponentType, ReactNode } from "react";
import type { AtlasFooterPart } from "@agentshub/core/atlas/footer";
import type { AtlasPart } from "@agentshub/core/atlas/plural";
import type { TaskOverlay } from "@agentshub/core/atlas/overlays";
import type { AtlasDrawn, AtlasSelected, ViewWrite } from "@agentshub/core/atlas/selection";
import type { en } from "@agentshub/core/i18n/en";
import type { FilterRow } from "@agentshub/core/graph/view";
import type { ViewUrl } from "@agentshub/core/atlas/url";
import type { AtlasUnit } from "@agentshub/core/atlas/units";
import type { AtlasSet, AtlasViewId } from "@agentshub/core/atlas/views";

export interface AtlasCardData {
  view: AtlasViewId;
  units: readonly AtlasUnit[];
  capped: boolean;
  generatedAt: string | null;
  stale: string | null;
}

export interface AtlasScenarioItem {
  key: string;
  label: string;
}

export interface AtlasHomeData {
  cards: readonly AtlasCardData[];
  generation: AtlasGenerationRow | null;
  readAt: string;
  scenarios?: readonly AtlasScenarioItem[];
}

export interface AtlasHit {
  ref: string;
  kind: string;
  key: string;
  label: string;
  work: boolean;
}

export interface AtlasHitGroup {
  view: AtlasViewId;
  total: number;
  hits: readonly AtlasHit[];
}

/** `counted` false: its zeros are not numbers (a refresh over several organisations). */
export interface AtlasGenerationRow {
  id: string;
  at: string;
  by: string;
  slots: number;
  added: number;
  removed: number;
  dropped: number;
  attrsChanged: number;
  problems: number;
  notes: number;
  counted: boolean;
  /** Empty for a generation written before origins were recorded. */
  views?: readonly AtlasViewId[];
  /** The organisations the generation counted for: a push takes the source checks of these only. */
  orgs?: readonly number[];
  /** Absent means none was read, which says nothing (never a pass). */
  checks?: readonly AtlasCheckVerdict[];
}

/** `not-run` is a check that did not run, never a pass. */
export type AtlasCheckOutcome = "changed" | "unchanged" | "not-run";

export interface AtlasCheckRow {
  at: string;
  view: AtlasViewId;
  outcome: AtlasCheckOutcome;
  sourcesChanged: number;
  reason: string | null;
  orgId: number;
}

export interface AtlasCheckVerdict {
  view: AtlasViewId;
  outcome: AtlasCheckOutcome;
  sourcesChanged: number;
  reason: string | null;
}

export interface AtlasGenerations {
  rows: readonly AtlasGenerationRow[];
  hasMore: boolean;
  loading: boolean;
  error?: string | null;
  more: () => void;
}

/** A canvas view renders its own diagram, legend, minimap and zoom controls and reports its footer through
 * `onFooter`. It selects only by writing the URL; `resolveSelection` decides what is selected. */
export interface AtlasCanvasProps {
  /** No selection keys, by type or value. One object while only the selection changes. */
  url: ViewUrl;
  selection: AtlasSelected | null;
  set: AtlasSet;
  then: AtlasSet | null;
  measure: ((text: string, icon: boolean) => number) | null;
  viewport: { width: number; height: number };
  onUrl: (next: ViewWrite, push?: boolean) => void;
  /** Called whenever the footer parts change; never called means the frame's own totals line. */
  onFooter: (parts: readonly AtlasFooterPart[]) => void;
  /** The frame keeps what was handed over last; the view passes null on unmount. */
  onToolbar: (node: ReactNode | null) => void;
  /** The view's filter rows with its own counts; null on unmount. */
  onFilters: (f: AtlasFilters | null) => void;
  /** Drawn below the node's details; null on unmount. */
  onInspector: (node: ReactNode | null) => void;
  /** What the view lays out that a selection key can name; the frame resolves the selection against it. Never
   * called means nothing of the view's own can be selected. */
  onDrawn?: (drawn: AtlasDrawn | null) => void;
  /** The canvas scroller's real size, reported on layout and on resize. Until then `viewport` is a guess. */
  onViewport?: (v: { width: number; height: number }) => void;
  tasks?: TaskOverlay | null;
  at?: string;
}

export type AtlasFilterKey = "hide" | "hideEdges" | "hideStates" | "effects" | "impl";

export interface AtlasFilters {
  nodes?: readonly FilterRow<string>[];
  edges?: readonly FilterRow<string>[];
  groups?: readonly { id: string; title: AtlasPart | { key: keyof typeof en; args: Record<string, string | number> }; key: AtlasFilterKey; rows: readonly FilterRow<string>[] }[];
}

export type AtlasCanvases = Partial<Record<AtlasViewId, ComponentType<AtlasCanvasProps>>>;

import { createContext, useCallback, useEffect, useMemo, useRef } from "react";
import { layoutStamp, writeAlone, type AtlasDrawn, type ViewWrite } from "@agentshub/core/atlas/selection";
import { writeAtlasUrl } from "@agentshub/core/atlas/write";
import type { CanvasContext } from "@agentshub/core/atlas/canvas";
import { diffSets, type AtlasDiff } from "@agentshub/core/atlas/diff";
import { t } from "@agentshub/core/i18n/t";
import { fitBandLevel, type BandLayoutInput } from "@agentshub/core/layout/bands";
import type { ZoomLevel } from "@agentshub/core/layout/types";
import type { ZoomLevelItem } from "../../ui/diagram/ZoomControls";
import type { AtlasCanvasProps } from "../types";

/** Set while the frame shows `diff=1`: every canvas view draws the marks' legend and words and counts the
 * held-back ones. */
export const AtlasDiffContext = createContext<AtlasDiff | null>(null);

/** The size is compared by value: a new viewport object of the same size derives nothing again. */
export function useCanvasContext(p: Pick<AtlasCanvasProps, "url" | "set" | "then" | "viewport">): CanvasContext {
  const { width, height } = p.viewport;
  const { set, then } = p;
  const diff = p.url.diff;
  return useMemo(() => ({ viewport: { width, height }, diff: diff && then !== null ? diffSets(then, set) : null }), [width, height, diff, then, set]);
}

export const bandLevels: readonly ZoomLevelItem[] = (["far", "middle", "near"] as const).map((id) => ({ id, label: t(`atlasProject.zoom.${id}`) }));

export function fitLevel(input: BandLayoutInput): ZoomLevel {
  const { zoom: _zoom, ...rest } = input;
  return fitBandLevel(rest);
}

export function useSlot<T>(send: (value: T | null) => void, value: T | null): void {
  const latest = useRef(send);
  latest.current = send;
  useEffect(() => latest.current(value), [value]);
  useEffect(() => () => latest.current(null), []);
}
/** The one way a view writes: it asks the frame for a change. A state a reload would not read back is refused
 * (throws under a test runner). One function for the view's life, as memoized nodes call it. */
export function useOnUrl(p: Pick<AtlasCanvasProps, "onUrl">): (next: ViewWrite, push?: boolean) => void {
  const latest = useRef(p);
  latest.current = p;
  return useCallback((next: ViewWrite, push?: boolean) => {
    const alone = writeAlone(next);
    if (writeAtlasUrl(alone, alone).refused) return;
    if (push === undefined) latest.current.onUrl(next);
    else latest.current.onUrl(next, push);
  }, []);
}
/** Also re-sent when the URL lays out again or a set arrives: the frame judges a stale key only against what was
 * drawn with its current sets. */
export function useDrawn(p: Pick<AtlasCanvasProps, "url" | "set" | "then" | "onDrawn">, drawn: AtlasDrawn): void {
  const latest = useRef(p.onDrawn);
  latest.current = p.onDrawn;
  const at = layoutStamp(p.url);
  useEffect(() => latest.current?.(drawn), [drawn, at, p.set, p.then]);
  useEffect(() => () => latest.current?.(null), []);
}

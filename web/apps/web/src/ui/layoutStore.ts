import { useCallback, useEffect, useState } from "react";

/** Layout is kept per browser, not per account. A value that does not parse, or has the wrong shape, reads as
 * nothing stored. */
export const layoutPrefix = "aghub.layout.v1.";
/** Keys of an older shape: dropped on the first read, never read. */
export const legacyPrefix = "agents-hub.layout.";

let legacyDropped = false;
export function dropLegacyLayout() {
  if (legacyDropped) return;
  legacyDropped = true;
  try {
    for (let i = localStorage.length - 1; i >= 0; i--) {
      const k = localStorage.key(i);
      if (k?.startsWith(legacyPrefix)) localStorage.removeItem(k);
    }
  } catch {
    // Storage refused: nothing to drop either.
  }
}

export function readLayout<T>(key: string, parse: (raw: unknown) => T | null): T | null {
  dropLegacyLayout();
  try {
    const raw = localStorage.getItem(layoutPrefix + key);
    if (raw === null) return null;
    return parse(JSON.parse(raw));
  } catch {
    // corrupted JSON or storage refused: the defaults
    return null;
  }
}

export function writeLayout(key: string, value: unknown) {
  try {
    localStorage.setItem(layoutPrefix + key, JSON.stringify(value));
  } catch {
    // storage full or refused: the layout lives until the page closes
  }
}

export function clearLayout(key: string) {
  try {
    localStorage.removeItem(layoutPrefix + key);
  } catch {
    // storage refused: nothing was stored either
  }
}

const resetListeners = new Set<(keys: readonly string[]) => void>();
export function onLayoutReset(fn: (keys: readonly string[]) => void) {
  resetListeners.add(fn);
  return () => void resetListeners.delete(fn);
}
export function resetLayouts(keys: readonly string[]) {
  for (const k of keys) clearLayout(k);
  for (const fn of [...resetListeners]) fn(keys);
}

export type ScreenKey = "tasks" | "facts" | "graph" | "atlas";
export type ScreenPart = "left" | "right" | "inbox" | "split";
export const screenTables: Record<ScreenKey, readonly string[]> = {
  tasks: ["tasks.list", "tasks.board"],
  facts: ["facts.list", "facts.directories", "facts.import.unresolved", "facts.import.pairs"],
  graph: ["graph.minimap"],
  atlas: ["atlas.minimap"],
};
export function screenOfPlace(place: string): ScreenKey | null {
  if (place === "tasks") return "tasks";
  if (place === "facts" || place === "graph" || place === "atlas") return place;
  return null;
}
/** Collapsed islands are not layout. */
export function resetScreenLayout(screen: ScreenKey) {
  resetLayouts([screen, ...screenTables[screen]]);
}

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
const finite = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);

/** Only finite numbers are kept. */
export function parseScreenLayout(raw: unknown): Partial<Record<ScreenPart, number>> | null {
  if (!isRecord(raw)) return null;
  const out: Partial<Record<ScreenPart, number>> = {};
  for (const part of ["left", "right", "inbox", "split"] as const) if (finite(raw[part])) out[part] = Math.round(raw[part]);
  return out;
}

const clampSize = (n: number, min: number, max: number) => Math.round(Math.max(min, Math.min(max, n)));

/** Clamped to the current limits on read. `fallback` null: the content decides until the user sizes the pane. */
export function useScreenSize(screen: ScreenKey, part: ScreenPart, fallback: number | null, min: number, max: number) {
  const stored = () => {
    const v = readLayout(screen, parseScreenLayout)?.[part];
    return v === undefined ? fallback : clampSize(v, min, max);
  };
  const [size, setSize] = useState<number | null>(stored);
  useEffect(() => onLayoutReset((keys) => keys.includes(screen) && setSize(fallback)), [screen, fallback]);
  const set = useCallback(
    (n: number, live?: boolean) => {
      setSize(n);
      // A drag stores its size once, when it ends.
      if (!live) writeLayout(screen, { ...readLayout(screen, parseScreenLayout), [part]: n });
    },
    [screen, part],
  );
  const reset = useCallback(() => {
    setSize(fallback);
    const next = { ...readLayout(screen, parseScreenLayout) };
    delete next[part];
    if (Object.keys(next).length === 0) clearLayout(screen);
    else writeLayout(screen, next);
  }, [screen, part, fallback]);
  return [size, set, reset] as const;
}

export interface TableLayout {
  widths: Record<string, number>;
  order: string[];
  state: Record<string, "show" | "hide">;
}

export const emptyTableLayout: TableLayout = { widths: {}, order: [], state: {} };

export const isEmptyTableLayout = (l: TableLayout) => Object.keys(l.widths).length === 0 && l.order.length === 0 && Object.keys(l.state).length === 0;

/** Keys of columns that no longer exist stay stored and are ignored by the table. */
export function parseTableLayout(raw: unknown): TableLayout | null {
  if (!isRecord(raw)) return null;
  const widths: Record<string, number> = {};
  if (isRecord(raw.w)) for (const [k, v] of Object.entries(raw.w)) if (finite(v) && v > 0) widths[k] = Math.round(v);
  const order = Array.isArray(raw.order) ? raw.order.filter((k): k is string => typeof k === "string") : [];
  const state: Record<string, "show" | "hide"> = {};
  if (isRecord(raw.cols)) for (const [k, v] of Object.entries(raw.cols)) if (v === "show" || v === "hide") state[k] = v;
  return { widths, order: [...new Set(order)], state };
}

export const serializeTableLayout = (l: TableLayout) => ({ w: l.widths, order: l.order, cols: l.state });

/** Leading locked columns keep their place; a column the store does not know goes to its default place. */
export function orderByLayout<C extends { key: string; locked?: boolean }>(columns: readonly C[], order: readonly string[]): C[] {
  let nLocked = 0;
  while (nLocked < columns.length && columns[nLocked]!.locked) nLocked++;
  const head = columns.slice(0, nLocked);
  const rest = columns.slice(nLocked);
  const byKey = new Map(rest.map((c) => [c.key, c]));
  const result = order.filter((k) => byKey.has(k)).map((k) => byKey.get(k)!);
  if (result.length === 0) return [...columns];
  rest.forEach((c, i) => {
    if (result.includes(c)) return;
    const prev = i > 0 ? result.indexOf(rest[i - 1]!) : -1;
    result.splice(prev + 1, 0, c);
  });
  return [...head, ...result];
}

export function moveKey(keys: readonly string[], key: string, target: string, side: "before" | "after"): string[] {
  if (key === target) return [...keys];
  const rest = keys.filter((k) => k !== key);
  const at = rest.indexOf(target);
  if (at < 0) return [...keys];
  rest.splice(side === "before" ? at : at + 1, 0, key);
  return rest;
}

import { useEffect, useLayoutEffect, useRef, useState } from "react";

/** A `#n` suffix restarts a running pulse. */
export type PulseState = "pulse" | "peak" | "trace";

/** Matches `motion-pulse-trace` in tokens.css. */
export const pulseTraceMs = 60_000;

/** Cleared after this, so the same line can be said again. */
export const announceMs = 1_500;

export const prefersReducedMotion = (): boolean => typeof window !== "undefined" && typeof window.matchMedia === "function" && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

const stateOf = (value: string): PulseState | null => {
  const head = value.split("#")[0];
  return head === "pulse" || head === "peak" || head === "trace" ? head : null;
};

export interface PulseOptions {
  /** A row that becomes selected loses its edge (it is read now); one already selected when its change arrives
   * keeps it. */
  selected?: readonly string[];
  onArrive?: (ids: string[]) => void;
}

/** Reduced motion turns a `pulse` into the edge alone; the edge goes after `pulseTraceMs` or on selection. */
export function usePulses(pulse: Record<string, string> | undefined, prefix: string, getEl: (id: string) => HTMLElement | null | undefined, options: PulseOptions = {}): Record<string, PulseState> {
  const map = pulse ?? {};
  const [expired, setExpired] = useState<Record<string, string>>({});
  const seen = useRef<Record<string, string> | null>(null);
  const timers = useRef(new Map<string, { value: string; timer: ReturnType<typeof setTimeout> }>());
  const reduced = prefersReducedMotion();
  const selected = options.selected ?? [];
  const wasSelected = useRef<ReadonlySet<string>>(new Set(selected));
  const onArrive = useRef(options.onArrive);
  onArrive.current = options.onArrive;

  useLayoutEffect(() => {
    const next: Record<string, string> = {};
    const arrived: string[] = [];
    for (const [id, raw] of Object.entries(map)) {
      const value = String(raw);
      next[id] = value;
      const before = seen.current?.[id];
      if (stateOf(value) === null || before === value) continue;
      if (seen.current !== null) arrived.push(id);
      if (reduced || stateOf(value) !== "pulse" || before === undefined) continue;
      const el = getEl(id);
      if (!el) continue;
      el.classList.remove(`${prefix}pulse`);
      void el.offsetWidth; // A reflow, so the animation starts again.
      el.classList.add(`${prefix}pulse`);
    }
    seen.current = next;
    if (arrived.length > 0) onArrive.current?.(arrived);
  });

  useEffect(() => {
    const armed = timers.current;
    for (const [id, raw] of Object.entries(map)) {
      const value = String(raw);
      const state = stateOf(value);
      if (state === null || state === "peak") continue;
      if (armed.get(id)?.value === value) continue;
      if (armed.has(id)) clearTimeout(armed.get(id)!.timer);
      armed.set(id, { value, timer: setTimeout(() => setExpired((e) => ({ ...e, [id]: value })), pulseTraceMs) });
    }
    for (const [id, entry] of armed) {
      if (id in map) continue;
      clearTimeout(entry.timer);
      armed.delete(id);
    }
    // A dropped id is forgotten, so the same value sent later pulses again.
    setExpired((e) => (Object.keys(e).some((id) => !(id in map)) ? Object.fromEntries(Object.entries(e).filter(([id]) => id in map)) : e));
    for (const id of selected) {
      const value = id in map ? String(map[id]) : null;
      if (wasSelected.current.has(id) || value === null || stateOf(value) === null || stateOf(value) === "peak") continue;
      setExpired((e) => (e[id] === value ? e : { ...e, [id]: value }));
    }
    wasSelected.current = new Set(selected);
  });
  useEffect(
    () => () => {
      for (const entry of timers.current.values()) clearTimeout(entry.timer);
      timers.current.clear();
    },
    [],
  );

  const out: Record<string, PulseState> = {};
  for (const [id, raw] of Object.entries(map)) {
    const value = String(raw);
    const state = stateOf(value);
    if (state === null || expired[id] === value) continue;
    out[id] = reduced && state === "pulse" ? "trace" : state;
  }
  return out;
}

/** Once per render however many arrive, not on the first one: for one live region over many items. */
export function useArrivals(pulse: Record<string, string> | undefined, onArrive: (ids: string[]) => void): void {
  const seen = useRef<Record<string, string> | null>(null);
  const call = useRef(onArrive);
  call.current = onArrive;
  useLayoutEffect(() => {
    const next: Record<string, string> = {};
    const arrived: string[] = [];
    for (const [id, raw] of Object.entries(pulse ?? {})) {
      const value = String(raw);
      next[id] = value;
      if (stateOf(value) !== null && seen.current !== null && seen.current[id] !== value) arrived.push(id);
    }
    seen.current = next;
    if (arrived.length > 0) call.current(arrived);
  });
}

/** Cleared after `announceMs`, so a repeated line is announced again. */
export function useAnnouncer(): [string, (text: string) => void] {
  const [text, setText] = useState("");
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(timer.current), []);
  const say = (line: string) => {
    clearTimeout(timer.current);
    setText(line);
    timer.current = setTimeout(() => setText(""), announceMs);
  };
  return [text, say];
}

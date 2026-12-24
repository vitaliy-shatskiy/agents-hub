/** Focuses kept for `Backspace`. */
export const focusHistoryCap = 50;

/** The focus history after focusing `ref` (the last entry is the current focus): a no-op for the current focus; the oldest
 * entries fall off past 50. Never mutates `h`. */
export function pushFocus(h: readonly string[], ref: string): string[] {
  if (h.length > 0 && h[h.length - 1] === ref) return [...h];
  return [...h, ref].slice(-focusHistoryCap);
}

/** One step back: the current focus leaves; the new focus is the entry before it, null past the start. */
export function backFocus(h: readonly string[]): { history: string[]; focus: string | null } {
  const history = h.slice(0, -1);
  return { history, focus: history.length > 0 ? (history[history.length - 1] as string) : null };
}

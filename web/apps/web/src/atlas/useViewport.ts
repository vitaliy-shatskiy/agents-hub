import { useCallback, useState } from "react";

export const guessViewport = () => ({ width: Math.max(320, window.innerWidth - 700), height: Math.max(240, window.innerHeight - 200) });

/** A report of the same size keeps the same object, so nothing derives again. */
export function useViewport(): [{ width: number; height: number }, (v: { width: number; height: number }) => void] {
  const [viewport, setViewport] = useState(guessViewport);
  const report = useCallback((v: { width: number; height: number }) => setViewport((was) => (was.width === v.width && was.height === v.height ? was : v)), []);
  return [viewport, report];
}

import { useEffect, useRef } from "react";
import { onBecomes, reachable, session } from "../state";

/** Calls `fn` on each sign-in that follows a lost session; returns the unsubscribe. */
export const onSignIn = (fn: () => void) => onBecomes(session, (s) => s === "signedIn", fn);

/** Calls `fn` each time an unreachable hub answers again; returns the unsubscribe. */
export const onReachableAgain = (fn: () => void) => onBecomes(reachable, (up) => up, fn);
export function useOnSignIn(fn: () => void): void {
  const latest = useRef(fn);
  latest.current = fn;
  useEffect(() => onSignIn(() => latest.current()), []);
}

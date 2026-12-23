import { useSyncExternalStore } from "react";
import { createSaveQueue } from "@agentshub/core/session/saves";

export function store<T>(initial: T) {
  let value = initial;
  const listeners = new Set<() => void>();
  return {
    get: () => value,
    set: (next: T) => {
      if (Object.is(next, value)) return;
      value = next;
      listeners.forEach((l) => l());
    },
    subscribe: (l: () => void) => {
      listeners.add(l);
      return () => void listeners.delete(l);
    },
  };
}
export type Store<T> = ReturnType<typeof store<T>>;

/** Calls `fn` on each change from an unwanted value to a wanted one; returns an unsubscribe. */
export function onBecomes<T>(s: Store<T>, wanted: (value: T) => boolean, fn: () => void): () => void {
  let was = wanted(s.get());
  return s.subscribe(() => {
    const now = wanted(s.get());
    if (now && !was) fn();
    was = now;
  });
}
export const useStore = <T>(s: Store<T>) => useSyncExternalStore(s.subscribe, s.get);

/** signedOut: the page never had a session (it goes to /signin). expired: the session ended while the page was
 * open (banner, D121). */
export type Session = "unknown" | "signedIn" | "signedOut" | "expired";

export const session = store<Session>("unknown");

export const reachable = store(true);

/** The last change-log Seq seen: the change feed resumes from it across subscriptions. */
export const lastSeq = store<number | null>(null);

/** Saves pressed while signed out wait here (D120). */
export const saves = createSaveQueue();

let signIns = 0;
export const signInStamp = () => signIns;

export function newSession(next: "signedIn" | "unknown") {
  signIns++;
  session.set(next);
}

/** D121: only a page that had a session shows the expired banner. A 401 to a request sent before the latest
 * sign-in belongs to the replaced session and is ignored. */
export function unauthorized(sentAt = signIns) {
  if (sentAt !== signIns) return;
  const s = session.get();
  if (s === "signedIn") {
    saves.hold();
    session.set("expired");
  } else if (s === "unknown") session.set("signedOut");
}

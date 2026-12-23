import type { ChangeEvent } from "./changes";

type Listener = (e: ChangeEvent) => void;

const listeners = new Set<Listener>();

/** In Seq order, `truncated` events too. One listener's throw never stops the others. */
export const changeBus = {
  emit(e: ChangeEvent) {
    for (const fn of [...listeners]) {
      try {
        fn(e);
      } catch (error) {
        console.error("changeBus listener failed", error);
      }
    }
  },
  on(fn: Listener): () => void {
    // A function listening twice is told once per `on`.
    const own: Listener = (e) => fn(e);
    listeners.add(own);
    return () => void listeners.delete(own);
  },
};

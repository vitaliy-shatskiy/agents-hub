import { saves, store } from "../../state";
import type { ProvenanceProps } from "../../ui/Note";

/** D120: `mine` is the draft, `base` the value the editor opened on, `revision` the one the conflict was read at
 * (Keep mine saves against it). */
export interface Reopened {
  mine: string | null;
  theirs: string | null;
  by: ProvenanceProps;
  base?: string | null;
  revision?: number;
}

type Listener = (o: Reopened) => void;

const key = (taskId: string, field: string) => `${taskId}\u0000${field}`;
const listeners = new Map<string, Set<Listener>>();
/** A reopen with no editor mounted waits for one; the draft is never dropped. */
const pending = new Map<string, Reopened>();

export const waitingFields = store<ReadonlySet<string>>(new Set());

/** A queued Save that meets CONFLICT reopens its editor here (D120). */
export const fieldEdits = {
  reopen(taskId: string, field: string, o: Reopened): void {
    const k = key(taskId, field);
    fieldEdits.setWaiting(taskId, field, false);
    const own = listeners.get(k);
    if (own && own.size > 0) for (const fn of [...own]) fn(o);
    else pending.set(k, o);
  },
  /** A reopen that came while no editor listened is delivered at once. */
  on(taskId: string, field: string, fn: Listener): () => void {
    const k = key(taskId, field);
    const own = listeners.get(k) ?? new Set<Listener>();
    listeners.set(k, own);
    const mine: Listener = (o) => fn(o);
    own.add(mine);
    const held = pending.get(k);
    if (held) {
      pending.delete(k);
      fn(held);
    }
    return () => {
      own.delete(mine);
      if (own.size === 0) listeners.delete(k);
    };
  },
  setWaiting(taskId: string, field: string, on: boolean): void {
    const k = key(taskId, field);
    const now = waitingFields.get();
    if (now.has(k) === on) return;
    const next = new Set(now);
    if (on) next.add(k);
    else next.delete(k);
    waitingFields.set(next);
  },
  isWaiting: (set: ReadonlySet<string>, taskId: string, field: string) => set.has(key(taskId, field)),
  reset(): void {
    listeners.clear();
    forget();
  },
};

/** After `saves.clear()` the old session's waiting marks and untaken reopens go too. */
function forget() {
  pending.clear();
  waitingFields.set(new Set());
}
saves.onClear(forget);

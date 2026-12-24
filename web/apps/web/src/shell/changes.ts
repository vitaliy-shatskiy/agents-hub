import { lastSeq } from "../state";
import { changeBus } from "./changeBus";

/** The change fields are null on a `truncated` event: the hub skipped a backlog and screens refetch. */
export interface ChangeEvent {
  seq: number;
  truncated: boolean;
  entity: string | null;
  entityId: number | null;
  op: string | null;
  at: string | null;
  agent: string | null;
  session: string | null;
}

export interface FollowDeps {
  head: () => Promise<number | null>;
  /** `ended` is an end the client did not ask for. */
  subscribe: (afterSeq: number, on: { next: (e: ChangeEvent) => void; ended: () => void }) => () => void;
  /** `ok`: the session holds; `ended`: the hub refused it; `lost`: no answer. */
  check: () => Promise<"ok" | "ended" | "lost">;
}

export const restartAfterMs = 1_000;

/** Follows from the last Seq seen, or from the head on the first run, so old changes never arrive as new. An end
 * the client did not ask for checks the session at once (D121). */
export function followChanges(d: FollowDeps): () => void {
  let stopped = false;
  let end = () => {};
  let timer: ReturnType<typeof setTimeout> | undefined;

  const start = (after: number) => {
    if (stopped) return;
    end();
    end = d.subscribe(after, {
      next: (e) => {
        if (e.truncated) void retake(e.seq);
        else lastSeq.set(Math.max(e.seq, lastSeq.get() ?? 0));
        changeBus.emit(e);
      },
      ended: () => recheck(),
    });
  };

  const recheck = () => {
    void d.check().then((state) => {
      if (stopped || state === "ended") return;
      timer = setTimeout(state === "ok" ? () => start(lastSeq.get() ?? 0) : recheck, restartAfterMs);
    });
  };

  const retake = async (truncatedAt: number) => {
    const head = await d.head().catch(() => null);
    if (stopped) return;
    if (head === null) {
      // The hub gave no head: go on after the backlog.
      lastSeq.set(truncatedAt);
      return;
    }
    lastSeq.set(head);
    start(head);
  };

  // Never from 0: without a known Seq the head comes first.
  const begin = () => {
    const known = lastSeq.get();
    if (known !== null) return start(known);
    void d
      .head()
      .catch(() => null)
      .then((head) => {
        if (stopped) return;
        if (head === null) timer = setTimeout(begin, restartAfterMs);
        else {
          lastSeq.set(head);
          start(head);
        }
      });
  };
  begin();

  return () => {
    stopped = true;
    clearTimeout(timer);
    end();
  };
}

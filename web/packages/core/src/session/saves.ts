import { HttpError } from "../relay/environment";

/**
 * A CONFLICT answer after the refetch. The send only reports it; the queue acts after its life check, so a late answer
 * reaches no one (D120).
 */
export interface SaveConflict {
  outcome: "resend" | "nothing" | "conflict";
  /** The draft again with the fresh revision; a second conflict it answers is never resent: it reopens. */
  resend: () => Promise<void | SaveConflict>;
  /** Reopens the field's editor with the draft as "mine" and the conflict notice; nothing is saved. */
  reopen: () => void;
}

/** One pressed Save: what it is called in the toast, and the mutation that sends it. */
export interface PendingSave {
  label: string;
  send: () => Promise<void | SaveConflict>;
}

/** What a resume did: the Saves sent, the ones a conflict reopened in their editor (neither sent nor failed), the ones
 * that failed for another reason than the session (taken out, never resent: the write may have landed), and whether a
 * 401 held the rest. */
export interface ResumeResult {
  sent: string[];
  reopened: string[];
  failed: { label: string; error: unknown }[];
  held: boolean;
}

/** The second answer of a conflict: none, or one they already made, is a save; any other is never resent. */
const settled = (again: void | SaveConflict) => !again || again.outcome === "nothing";

const unauthorized = (e: unknown) => e instanceof HttpError && e.status === 401;

/** The queue from one clear() to the next. A continuation works on the life it began in, never on the current one,
 * and clear() holds the old life for good: nothing in it is sent again, and its run reports no answer that comes
 * after the clear. So no effect of an old session can reach a new one. */
interface Life {
  held: boolean;
  waiting: PendingSave[];
  /** The resume in flight; a second resume() joins it. */
  running: Promise<ResumeResult> | null;
  /** resume() calls so far: a 401 to a request made before the latest one is the replaced session's and holds nothing. */
  signIns: number;
  /** Requests started so far: a refused Save is never sent again after a newer one went out, which it could overwrite. */
  sends: number;
}

const fresh = (): Life => ({ held: false, waiting: [], running: null, signIns: 0, sends: 0 });

/**
 * Saves pressed while the session is gone (D120) wait and are sent in order on resume; an open editor only registers its
 * name for the sign-in toast.
 */
export function createSaveQueue() {
  let life = fresh();
  const editors = new Map<symbol, string>();
  const onClear = new Set<() => void>();

  async function run(e: Life): Promise<ResumeResult> {
    const result: ResumeResult = { sent: [], reopened: [], failed: [], held: false };
    await Promise.resolve(); // resume() stores this run before it can end and reset `running`
    while (!e.held && e.waiting.length > 0) {
      const s = e.waiting[0]!;
      const signIns = e.signIns;
      let failure: { error: unknown } | null = null;
      let answer: void | SaveConflict = undefined;
      e.sends++; // only an older direct Save can be in flight beside this one: a resend here never overtakes a newer one
      try {
        answer = await s.send();
      } catch (error) {
        failure = { error };
      }
      if (e !== life) break; // cleared while in flight: the answer is the old session's and reaches no one
      // a conflict: resent once when the field did not change meanwhile, else (or on a second conflict) reopened
      let reopen: (() => void) | null = null;
      if (answer?.outcome === "conflict") reopen = answer.reopen;
      else if (answer?.outcome === "resend") {
        e.sends++;
        try {
          const again = await answer.resend();
          if (e !== life) break; // the same check before acting on the resend's answer
          if (!settled(again)) reopen = (again as SaveConflict).reopen;
        } catch (error) {
          if (e !== life) break;
          failure = { error };
        }
      }
      if (failure && unauthorized(failure.error)) {
        if (signIns === e.signIns) e.held = true;
        continue; // else refused for the session the latest sign-in replaced: it goes again
      }
      const i = e.waiting.indexOf(s);
      if (i >= 0) e.waiting.splice(i, 1);
      if (!failure && reopen) {
        try {
          reopen();
          result.reopened.push(s.label);
        } catch (error) {
          failure = { error };
        }
      }
      if (failure) result.failed.push({ label: s.label, error: failure.error });
      else if (!reopen) result.sent.push(s.label);
    }
    if (e === life) result.held = e.held; // a 401 of its own or a hold() that landed while it ran
    e.running = null; // in the same tick as the last look at `waiting`, so a later Save sees the queue idle
    return result;
  }

  return {
    hold() {
      life.held = true;
    },
    waiting: () => life.waiting.map((s) => s.label),
    /** Sent at once while signed in and nothing waits; a 401 holds the queue and the Save waits ahead of the rest, or
     * rejects when a newer Save went out while it was in flight. A conflict is acted on as in a resume: `reopened`
     * (never `sent`) when the editor reopened; `cleared` when the session was replaced before its answer came, which
     * is then acted on by no one. */
    async save(s: PendingSave): Promise<"sent" | "waiting" | "reopened" | "cleared"> {
      const e = life;
      for (;;) {
        if (e.held || e.running || e.waiting.length > 0) {
          e.waiting.push(s);
          return "waiting";
        }
        const signIns = e.signIns;
        let sends = ++e.sends;
        let resending = false;
        try {
          const answer = await s.send();
          if (!answer) return "sent";
          if (e !== life) return "cleared"; // the answer is the old session's: no resend, no reopen
          if (answer.outcome === "nothing") return "sent";
          if (answer.outcome === "resend") {
            sends = ++e.sends;
            resending = true;
            const again = await answer.resend();
            if (e !== life) return "cleared";
            if (settled(again)) return "sent";
            (again as SaveConflict).reopen();
            return "reopened";
          }
          answer.reopen();
          return "reopened";
        } catch (error) {
          if (resending && e !== life) return "cleared"; // the resend's failure is the old session's: nothing acts on it
          // a Save sent after this one may land: waiting or going again, this older one could overwrite it, so it fails
          if (!unauthorized(error) || sends !== e.sends) throw error;
          if (signIns === e.signIns) e.held = true;
          else if (!e.held && !e.running) continue; // refused for the session the latest sign-in replaced: once more
          e.waiting.unshift(s); // pressed before every Save that waits now
          return "waiting";
        }
      }
    },
    /** After a sign-in: the waiting Saves in order; a resume already running is the one returned, and it goes on
     * under the new session. */
    resume(): Promise<ResumeResult> {
      life.held = false;
      life.signIns++;
      return (life.running ??= run(life));
    },
    /** Sign-out, or a sign-in from the sign-in page: the old session's Saves go, and nothing of them comes back. */
    clear() {
      life.held = true;
      life = fresh();
      for (const fn of [...onClear]) fn();
    },
    /** Called after every clear(): what the page shows of the old session's Saves (a "waits for sign-in" mark, a held
     * reopen) goes with them. The returned function stops it. */
    onClear(fn: () => void): () => void {
      onClear.add(fn);
      return () => void onClear.delete(fn);
    },
    /** An editor that is open now; the returned function closes it. */
    open(label: string): () => void {
      const key = Symbol(label);
      editors.set(key, label);
      return () => void editors.delete(key);
    },
    stillOpen: () => [...editors.values()],
  };
}

export type SaveQueue = ReturnType<typeof createSaveQueue>;

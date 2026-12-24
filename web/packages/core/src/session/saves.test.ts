import { describe, expect, it, vi } from "vitest";
import { HttpError } from "../relay/environment";
import { createSaveQueue, type ResumeResult, type SaveConflict } from "./saves";

const ok = () => vi.fn(async () => {});
const nothing: ResumeResult = { sent: [], reopened: [], failed: [], held: false };
const tick = () => Promise.resolve();
/** Runs every microtask the queue can still have queued: there are no timers and no I/O. */
const settle = async () => {
  for (let i = 0; i < 40; i++) await tick();
};

/** A send whose first request is in flight until the test answers it; every later request succeeds at once. */
function inFlight() {
  let answer: ((e?: unknown) => void) | undefined;
  const send = vi
    .fn<() => Promise<void>>()
    .mockImplementationOnce(() => new Promise<void>((resolve, reject) => (answer = (e) => (e ? reject(e) : resolve()))))
    .mockResolvedValue(undefined);
  return { send, answer: (e?: unknown) => answer?.(e) };
}

/** The microtask steps around the moment the request answers (step 3, no tick of its own): `act` runs before step
 * `at`, so each await boundary of the queue meets the event once - before the run's first step, while the request is
 * in flight, right as it answers and on each step after. */
const steps = 12;
const points = Array.from({ length: steps + 1 }, (_, i) => i);
async function walk(at: number, act: () => unknown, answer: () => void) {
  for (let i = 0; i <= steps; i++) {
    if (i === at) act();
    if (i === steps) break;
    if (i === 3) answer();
    else await tick();
  }
}

const outcomes = [
  ["succeeds", undefined],
  ["is refused with 401", new HttpError(401)],
  ["fails with 500", new HttpError(500)],
] as const;

describe("save queue (D120)", () => {
  it("signed in: a Save is sent at once", async () => {
    const q = createSaveQueue();
    const send = ok();
    expect(await q.save({ label: "Title of DM-1", send })).toBe("sent");
    expect(send).toHaveBeenCalledTimes(1);
  });

  it("signed out: Saves wait and go out in order after the sign-in; the labels name them", async () => {
    const q = createSaveQueue();
    const order: string[] = [];
    q.hold();
    expect(await q.save({ label: "a", send: () => Promise.resolve(void order.push("a")) })).toBe("waiting");
    expect(await q.save({ label: "b", send: () => Promise.resolve(void order.push("b")) })).toBe("waiting");
    expect(order).toEqual([]);
    expect(q.waiting()).toEqual(["a", "b"]);
    expect(await q.resume()).toEqual({ sent: ["a", "b"], reopened: [], failed: [], held: false });
    expect(order).toEqual(["a", "b"]);
    expect(q.waiting()).toEqual([]);
  });

  it("a Save refused with 401 waits instead of failing, and holds the queue", async () => {
    const q = createSaveQueue();
    const send = vi.fn().mockRejectedValueOnce(new HttpError(401)).mockResolvedValueOnce(undefined);
    expect(await q.save({ label: "a", send })).toBe("waiting");
    expect(await q.save({ label: "b", send: ok() })).toBe("waiting");
    expect((await q.resume()).sent).toEqual(["a", "b"]);
    expect(send).toHaveBeenCalledTimes(2);
  });

  it("a direct Save refused with 401 waits ahead of the Saves pressed while it was in flight", async () => {
    const q = createSaveQueue();
    const a = inFlight();
    const pressed = q.save({ label: "a", send: a.send });
    q.hold(); // another request met the expiry first
    expect(await q.save({ label: "b", send: ok() })).toBe("waiting");
    a.answer(new HttpError(401));
    expect(await pressed).toBe("waiting");
    expect(q.waiting()).toEqual(["a", "b"]);
    expect((await q.resume()).sent).toEqual(["a", "b"]);
  });

  it.each([
    ["has landed", true],
    ["is still in flight", false],
  ])("a direct Save refused for the replaced session is not sent again once a newer Save %s: it fails, the newer one stands", async (_, landed) => {
    const q = createSaveQueue();
    const writes: string[] = [];
    const s = inFlight();
    const b = inFlight();
    const pressed = q.save({ label: "X v1", send: () => s.send().then(() => void writes.push("v1")) }).then(
      (value) => ({ value }),
      (error: unknown) => ({ error }),
    );
    q.hold(); // another request met the expiry
    expect(await q.save({ label: "X v2", send: () => b.send().then(() => void writes.push("v2")) })).toBe("waiting");
    const run = q.resume(); // the sign-in: the waiting newer Save goes out
    await settle();
    if (landed) b.answer();
    await settle();
    const refused = new HttpError(401);
    s.answer(refused); // the old session's answer to the older Save
    await settle();
    if (!landed) b.answer();
    expect(await run).toEqual({ sent: ["X v2"], reopened: [], failed: [], held: false });
    expect(await pressed).toEqual({ error: refused });
    expect(writes).toEqual(["v2"]);
    expect([s.send.mock.calls.length, b.send.mock.calls.length]).toEqual([1, 1]);
    expect(q.waiting()).toEqual([]);
  });

  it("an expiry while a Save of the resume is in flight: it lands, the rest wait, and the result says held", async () => {
    const q = createSaveQueue();
    q.hold();
    const a = inFlight();
    await q.save({ label: "a", send: a.send });
    await q.save({ label: "b", send: ok() });
    const run = q.resume();
    await settle();
    q.hold();
    a.answer();
    expect(await run).toEqual({ sent: ["a"], reopened: [], failed: [], held: true });
    expect(q.waiting()).toEqual(["b"]);
  });

  it("a 401 during the resume keeps that Save and the rest waiting", async () => {
    const q = createSaveQueue();
    q.hold();
    await q.save({ label: "a", send: vi.fn().mockRejectedValueOnce(new HttpError(401)) });
    await q.save({ label: "b", send: ok() });
    expect(await q.resume()).toEqual({ sent: [], reopened: [], failed: [], held: true });
    expect(q.waiting()).toEqual(["a", "b"]);
  });

  it("a 401 mid-queue, then the next sign-in: the held Save goes once more, the sent one never again", async () => {
    const q = createSaveQueue();
    q.hold();
    const a = ok();
    const b = vi.fn().mockRejectedValueOnce(new HttpError(401)).mockResolvedValue(undefined);
    const c = ok();
    await q.save({ label: "a", send: a });
    await q.save({ label: "b", send: b });
    await q.save({ label: "c", send: c });
    expect(await q.resume()).toEqual({ sent: ["a"], reopened: [], failed: [], held: true });
    expect(q.waiting()).toEqual(["b", "c"]);
    expect(await q.save({ label: "d", send: ok() })).toBe("waiting");
    expect(await q.resume()).toEqual({ sent: ["b", "c", "d"], reopened: [], failed: [], held: false });
    expect([a.mock.calls.length, b.mock.calls.length, c.mock.calls.length]).toEqual([1, 2, 1]);
  });

  it("another failure during the resume takes that Save out and reports it, never resends it; the rest go on", async () => {
    const q = createSaveQueue();
    q.hold();
    const boom = new HttpError(500);
    const failing = vi.fn().mockRejectedValue(boom);
    await q.save({ label: "a", send: failing });
    await q.save({ label: "b", send: ok() });
    expect(await q.resume()).toEqual({ sent: ["b"], reopened: [], failed: [{ label: "a", error: boom }], held: false });
    await q.resume();
    expect(failing).toHaveBeenCalledTimes(1);
  });

  it("a send that throws before it returns a promise is a failure like any other: reported, the queue goes on", async () => {
    const q = createSaveQueue();
    q.hold();
    const boom = new Error("no request");
    await q.save({
      label: "a",
      send: () => {
        throw boom;
      },
    });
    await q.save({ label: "b", send: ok() });
    expect(await q.resume()).toEqual({ sent: ["b"], reopened: [], failed: [{ label: "a", error: boom }], held: false });
    expect(await q.save({ label: "c", send: ok() })).toBe("sent");
  });

  it("one resume at a time: a second call gets the running one; nothing is sent twice or dropped", async () => {
    const q = createSaveQueue();
    q.hold();
    const first = inFlight();
    const second = ok();
    await q.save({ label: "a", send: first.send });
    await q.save({ label: "b", send: second });
    const r1 = q.resume();
    const r2 = q.resume();
    expect(r2).toBe(r1);
    await settle();
    expect(first.send).toHaveBeenCalledTimes(1);
    first.answer();
    expect(await r1).toEqual({ sent: ["a", "b"], reopened: [], failed: [], held: false });
    expect(first.send).toHaveBeenCalledTimes(1);
    expect(second).toHaveBeenCalledTimes(1);
  });

  it("a resume with nothing waiting leaves the queue open: the next Save is sent", async () => {
    const q = createSaveQueue();
    expect(await q.resume()).toEqual(nothing);
    expect(await q.save({ label: "a", send: ok() })).toBe("sent");
  });

  it("clear: a sign-out drops the waiting Saves; the next resume sends none of them and the queue is open", async () => {
    const q = createSaveQueue();
    q.hold();
    const stale = ok();
    await q.save({ label: "stale", send: stale });
    q.clear();
    expect(q.waiting()).toEqual([]);
    expect(await q.resume()).toEqual(nothing);
    const fresh = ok();
    expect(await q.save({ label: "fresh", send: fresh })).toBe("sent");
    expect(stale).not.toHaveBeenCalled();
  });

  it("a new session's resume does not join the old one still in flight, and the old one ending leaves it alone", async () => {
    const q = createSaveQueue();
    q.hold();
    const old = inFlight();
    await q.save({ label: "old", send: old.send });
    const r1 = q.resume();
    await settle();
    q.clear();
    q.hold();
    const next = inFlight();
    await q.save({ label: "new", send: next.send });
    const r2 = q.resume();
    expect(r2).not.toBe(r1);
    await settle();
    old.answer();
    expect(await r1).toEqual(nothing);
    expect(q.resume()).toBe(r2); // still the one running: the old run did not reset it
    next.answer();
    expect(await r2).toEqual({ sent: ["new"], reopened: [], failed: [], held: false });
    expect([old.send.mock.calls.length, next.send.mock.calls.length]).toEqual([1, 1]);
  });

  it("clear() tells its listeners, once per clear, until they stop", () => {
    const q = createSaveQueue();
    const fn = vi.fn();
    const stop = q.onClear(fn);
    q.clear();
    expect(fn).toHaveBeenCalledTimes(1);
    stop();
    q.clear();
    expect(fn).toHaveBeenCalledTimes(1);
  });

  it("open editors are only named, never sent", () => {
    const q = createSaveQueue();
    const close = q.open("Description");
    q.open("Acceptance");
    expect(q.stillOpen()).toEqual(["Description", "Acceptance"]);
    close();
    expect(q.stillOpen()).toEqual(["Acceptance"]);
  });

  it("any other failure of a direct Save reaches the caller", async () => {
    const q = createSaveQueue();
    await expect(q.save({ label: "a", send: vi.fn().mockRejectedValue(new HttpError(500)) })).rejects.toBeInstanceOf(HttpError);
  });
});

describe("every step of a resume (D120)", () => {
  it.each(points)("a Save pressed at step %i goes out once, after the older one; the queue is open after", async (at) => {
    const q = createSaveQueue();
    const order: string[] = [];
    const a = inFlight();
    q.hold();
    await q.save({ label: "a", send: () => a.send().then(() => void order.push("a")) });
    const run = q.resume();
    let pressed: ReturnType<ReturnType<typeof createSaveQueue>["save"]> | undefined;
    await walk(
      at,
      () => (pressed = q.save({ label: "b", send: () => Promise.resolve(void order.push("b")) })),
      () => a.answer(),
    );
    await settle();
    const report = await run;
    expect(order).toEqual(["a", "b"]);
    expect([...report.sent, ...((await pressed) === "sent" ? ["b"] : [])]).toEqual(["a", "b"]);
    expect(q.waiting()).toEqual([]);
    expect(await q.save({ label: "c", send: ok() })).toBe("sent");
  });

  it.each(points)("an expiry and a new sign-in at step %i: a 401 of the replaced session holds nothing; each Save lands once", async (at) => {
    const q = createSaveQueue();
    const log: string[] = [];
    const a = inFlight();
    const b = ok();
    q.hold();
    await q.save({ label: "a", send: () => (log.push("send a"), a.send()) });
    await q.save({ label: "b", send: b });
    const first = q.resume();
    let second: Promise<ResumeResult> | undefined;
    await walk(
      at,
      () => (log.push("sign-in"), q.hold(), (second = q.resume())),
      () => a.answer(new HttpError(401)),
    );
    await settle();
    const reports = await Promise.all([...new Set([first, second!])]);
    if (log.indexOf("send a") < log.indexOf("sign-in")) {
      // refused for the session the sign-in replaced: it goes again under the new one
      expect(reports.flatMap((r) => r.sent)).toEqual(["a", "b"]);
      expect(q.waiting()).toEqual([]);
      expect(await q.save({ label: "c", send: ok() })).toBe("sent");
    } else {
      // sent after the sign-in, so the new session refused it: held, nothing lost
      expect(reports.at(-1)).toEqual({ sent: [], reopened: [], failed: [], held: true });
      expect(q.waiting()).toEqual(["a", "b"]);
      expect((await q.resume()).sent).toEqual(["a", "b"]);
    }
    expect([a.send.mock.calls.length, b.mock.calls.length]).toEqual([2, 1]);
  });

  describe.each(outcomes)("clear() while a Save of the resume %s", (_, outcome) => {
    it.each(points)("step %i: nothing of the old session afterwards, and the queue is a fresh one", async (at) => {
      const q = createSaveQueue();
      const log: string[] = [];
      const a = inFlight();
      q.hold();
      await q.save({ label: "a", send: () => (log.push("send a"), a.send()) });
      await q.save({ label: "b", send: () => Promise.resolve(void log.push("send b")) });
      const run = q.resume();
      await walk(
        at,
        () => (log.push("clear"), q.clear()),
        () => (log.push("answer a"), a.answer(outcome)),
      );
      await settle();
      const report = await run;
      const before = log.slice(0, log.indexOf("clear"));
      expect(log.slice(log.indexOf("clear")).filter((x) => x.startsWith("send"))).toEqual([]);
      for (const label of [...report.sent, ...report.failed.map((f) => f.label)]) expect(before).toContain(label === "a" ? "answer a" : "send b");
      if (report.held) expect(before).toContain("answer a");
      expect(q.waiting()).toEqual([]);
      expect(await q.resume()).toEqual(nothing);
      expect(await q.save({ label: "c", send: ok() })).toBe("sent");
    });
  });
});

describe("every step of a direct Save (D120)", () => {
  describe.each(outcomes)("clear() while the Save %s", (_, outcome) => {
    it.each(points)("step %i: its caller gets its own answer, and the queue is a fresh one", async (at) => {
      const q = createSaveQueue();
      const a = inFlight();
      const pressed = q.save({ label: "a", send: a.send }).then(
        (value) => ({ value }),
        (error: unknown) => ({ error }),
      );
      await walk(
        at,
        () => q.clear(),
        () => a.answer(outcome),
      );
      await settle();
      // a 401 makes it wait in the old session, which the clear drops: it is never sent again
      expect(await pressed).toEqual(outcome === undefined ? { value: "sent" } : outcome.status === 401 ? { value: "waiting" } : { error: outcome });
      expect(q.waiting()).toEqual([]);
      expect(await q.resume()).toEqual(nothing);
      expect(await q.save({ label: "c", send: ok() })).toBe("sent");
      expect(a.send).toHaveBeenCalledTimes(1);
    });
  });

  it.each(points)("an expiry and a new sign-in at step %i: its 401 of the replaced session holds nothing; it lands once", async (at) => {
    const q = createSaveQueue();
    const a = inFlight();
    const pressed = q.save({ label: "a", send: a.send });
    let resumed: Promise<ResumeResult> | undefined;
    await walk(
      at,
      () => (q.hold(), (resumed = q.resume())),
      () => a.answer(new HttpError(401)),
    );
    await settle();
    // refused before the sign-in: it waited and the resume sent it; refused after it: sent again at once
    expect((await resumed!).sent).toEqual((await pressed) === "waiting" ? ["a"] : []);
    expect(a.send).toHaveBeenCalledTimes(2);
    expect(q.waiting()).toEqual([]);
    expect(await q.save({ label: "c", send: ok() })).toBe("sent");
  });
});

/** A send's answer to CONFLICT after the refetch: the outcome, and spies for what the queue may do with it. */
function conflictOf(outcome: SaveConflict["outcome"], again?: () => Promise<void | SaveConflict>) {
  const c = { outcome, resend: vi.fn(again ?? (async () => {})), reopen: vi.fn() };
  return c satisfies SaveConflict;
}

/** An answer the test gives by hand. */
function deferredConflict() {
  let resolve: (c: void | SaveConflict) => void = () => undefined;
  const promise = new Promise<void | SaveConflict>((r) => (resolve = r));
  return { promise, resolve };
}

describe("a Save that meets CONFLICT (D120)", () => {
  it("saves: a reopened send is neither sent nor failed", async () => {
    const q = createSaveQueue();
    q.hold();
    const c = conflictOf("conflict");
    await q.save({ label: "Title of DEMO-142", send: () => Promise.resolve(c) });
    await q.save({ label: "b", send: ok() });
    expect(await q.resume()).toEqual({ sent: ["b"], reopened: ["Title of DEMO-142"], failed: [], held: false });
    expect(c.reopen).toHaveBeenCalledTimes(1);
    expect(c.resend).not.toHaveBeenCalled();
    expect(q.waiting()).toEqual([]);
  });

  it("a queued Save whose field did not change meanwhile goes again with the fresh revision, unasked", async () => {
    const q = createSaveQueue();
    q.hold();
    const c = conflictOf("resend");
    await q.save({ label: "a", send: () => Promise.resolve(c) });
    expect(await q.resume()).toEqual({ sent: ["a"], reopened: [], failed: [], held: false });
    expect(c.resend).toHaveBeenCalledTimes(1);
    expect(c.reopen).not.toHaveBeenCalled();
  });

  it("a queued Save they already made sends nothing more and counts as sent", async () => {
    const q = createSaveQueue();
    q.hold();
    const c = conflictOf("nothing");
    await q.save({ label: "a", send: () => Promise.resolve(c) });
    expect(await q.resume()).toEqual({ sent: ["a"], reopened: [], failed: [], held: false });
    expect([c.resend.mock.calls.length, c.reopen.mock.calls.length]).toEqual([0, 0]);
  });

  it("saves: a second conflict on resend reopens, never resends twice (through the resume)", async () => {
    const q = createSaveQueue();
    q.hold();
    const second = conflictOf("resend");
    const first = conflictOf("resend", () => Promise.resolve(second));
    await q.save({ label: "a", send: () => Promise.resolve(first) });
    expect(await q.resume()).toEqual({ sent: [], reopened: ["a"], failed: [], held: false });
    expect([first.resend.mock.calls.length, first.reopen.mock.calls.length]).toEqual([1, 0]);
    expect([second.resend.mock.calls.length, second.reopen.mock.calls.length]).toEqual([0, 1]);
  });

  it("saves: a second conflict on resend reopens, never resends twice (a direct Save)", async () => {
    const q = createSaveQueue();
    const second = conflictOf("resend");
    const first = conflictOf("resend", () => Promise.resolve(second));
    expect(await q.save({ label: "a", send: () => Promise.resolve(first) })).toBe("reopened");
    expect([first.resend.mock.calls.length, second.resend.mock.calls.length, second.reopen.mock.calls.length]).toEqual([1, 0, 1]);
  });

  it("a second answer they already made counts as sent, nothing reopened", async () => {
    const q = createSaveQueue();
    const first = conflictOf("resend", () => Promise.resolve(conflictOf("nothing")));
    expect(await q.save({ label: "a", send: () => Promise.resolve(first) })).toBe("sent");
    expect(first.reopen).not.toHaveBeenCalled();
  });

  it("direct save reopened by a conflict reports reopened, not sent", async () => {
    const q = createSaveQueue();
    const c = conflictOf("conflict");
    expect(await q.save({ label: "a", send: () => Promise.resolve(c) })).toBe("reopened");
    expect([c.resend.mock.calls.length, c.reopen.mock.calls.length]).toEqual([0, 1]);
    expect(await q.save({ label: "b", send: ok() })).toBe("sent");
  });

  it("a direct Save resent unasked reports sent; one they already made too", async () => {
    const q = createSaveQueue();
    const r = conflictOf("resend");
    expect(await q.save({ label: "a", send: () => Promise.resolve(r) })).toBe("sent");
    expect(r.resend).toHaveBeenCalledTimes(1);
    expect(await q.save({ label: "b", send: () => Promise.resolve(conflictOf("nothing")) })).toBe("sent");
  });

  it("a resend that fails for another reason is reported failed, never reopened or resent again", async () => {
    const q = createSaveQueue();
    q.hold();
    const boom = new HttpError(500);
    const c = conflictOf("resend", () => Promise.reject(boom));
    await q.save({ label: "a", send: () => Promise.resolve(c) });
    expect(await q.resume()).toEqual({ sent: [], reopened: [], failed: [{ label: "a", error: boom }], held: false });
    expect([c.resend.mock.calls.length, c.reopen.mock.calls.length]).toEqual([1, 0]);
  });

  it("a resend refused with 401 holds the queue; the Save waits and goes again after the next sign-in", async () => {
    const q = createSaveQueue();
    q.hold();
    const c = conflictOf("resend", () => Promise.reject(new HttpError(401)));
    const send = vi.fn<() => Promise<void | SaveConflict>>().mockResolvedValueOnce(c).mockResolvedValue(undefined);
    await q.save({ label: "a", send });
    expect(await q.resume()).toEqual({ sent: [], reopened: [], failed: [], held: true });
    expect(q.waiting()).toEqual(["a"]);
    expect(await q.resume()).toEqual({ sent: ["a"], reopened: [], failed: [], held: false });
    expect(send).toHaveBeenCalledTimes(2);
  });

  describe("saves: a conflict answered after clear() acts on nothing", () => {
    /** The new Life after the clear: a Save waits in it; the old answer must leave it and its result alone. */
    async function newLife(q: ReturnType<typeof createSaveQueue>) {
      q.hold();
      const x = ok();
      expect(await q.save({ label: "x", send: x })).toBe("waiting");
      return x;
    }

    it.each(["conflict", "resend", "nothing"] as const)("through the resume: the send answers %s after the clear", async (outcome) => {
      const q = createSaveQueue();
      q.hold();
      const c = conflictOf(outcome);
      const answer = deferredConflict();
      await q.save({ label: "a", send: () => answer.promise });
      const run = q.resume();
      await settle();
      q.clear();
      const x = await newLife(q);
      answer.resolve(c);
      await settle();
      expect(await run).toEqual(nothing);
      expect([c.resend.mock.calls.length, c.reopen.mock.calls.length]).toEqual([0, 0]);
      expect(q.waiting()).toEqual(["x"]);
      expect(x).not.toHaveBeenCalled();
      expect(await q.resume()).toEqual({ sent: ["x"], reopened: [], failed: [], held: false });
    });

    it("through the resume: the resend answers a second conflict after the clear", async () => {
      const q = createSaveQueue();
      q.hold();
      const second = conflictOf("conflict");
      const again = deferredConflict();
      const first = conflictOf("resend", () => again.promise);
      await q.save({ label: "a", send: () => Promise.resolve(first) });
      const run = q.resume();
      await settle();
      expect(first.resend).toHaveBeenCalledTimes(1);
      q.clear();
      await newLife(q);
      again.resolve(second);
      await settle();
      expect(await run).toEqual(nothing);
      expect([second.resend.mock.calls.length, second.reopen.mock.calls.length, first.reopen.mock.calls.length]).toEqual([0, 0, 0]);
      expect(q.waiting()).toEqual(["x"]);
    });

    it.each(["conflict", "resend", "nothing"] as const)("through a direct Save: the send answers %s after the clear", async (outcome) => {
      const q = createSaveQueue();
      const c = conflictOf(outcome);
      const answer = deferredConflict();
      const pressed = q.save({ label: "a", send: () => answer.promise });
      await settle();
      q.clear();
      const x = await newLife(q);
      answer.resolve(c);
      expect(await pressed).toBe("cleared");
      expect([c.resend.mock.calls.length, c.reopen.mock.calls.length]).toEqual([0, 0]);
      expect(q.waiting()).toEqual(["x"]);
      expect(x).not.toHaveBeenCalled();
    });

    it.each([
      ["refused with 401", new HttpError(401)],
      ["fails with 500", new HttpError(500)],
    ])("through a direct Save: the resend is %s after the clear - nothing acts on it", async (_, failure) => {
      const q = createSaveQueue();
      const again = deferredConflict();
      const first = conflictOf("resend", () => again.promise.then(() => Promise.reject(failure)));
      const pressed = q.save({ label: "a", send: () => Promise.resolve(first) });
      await settle();
      q.clear();
      const x = await newLife(q);
      again.resolve();
      expect(await pressed).toBe("cleared");
      expect(q.waiting()).toEqual(["x"]);
      expect(x).not.toHaveBeenCalled();
      expect(await q.resume()).toEqual({ sent: ["x"], reopened: [], failed: [], held: false });
    });

    it("through a direct Save: the resend answers a second conflict after the clear", async () => {
      const q = createSaveQueue();
      const second = conflictOf("conflict");
      const again = deferredConflict();
      const first = conflictOf("resend", () => again.promise);
      const pressed = q.save({ label: "a", send: () => Promise.resolve(first) });
      await settle();
      expect(first.resend).toHaveBeenCalledTimes(1);
      q.clear();
      await newLife(q);
      again.resolve(second);
      expect(await pressed).toBe("cleared");
      expect([second.resend.mock.calls.length, second.reopen.mock.calls.length, first.reopen.mock.calls.length]).toEqual([0, 0, 0]);
      expect(q.waiting()).toEqual(["x"]);
    });
  });
});

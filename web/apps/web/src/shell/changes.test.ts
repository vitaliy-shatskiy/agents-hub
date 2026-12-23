import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { lastSeq } from "../state";
import { changeBus } from "./changeBus";
import { followChanges, restartAfterMs, type ChangeEvent } from "./changes";

const ev = (seq: number, truncated = false): ChangeEvent => ({
  seq,
  truncated,
  entity: truncated ? null : "task",
  entityId: truncated ? null : seq,
  op: truncated ? null : "update",
  at: null,
  agent: null,
  session: null,
});

function feed(head: number | null, check: "ok" | "ended" | "lost" = "ok") {
  const subs: { after: number; next: (e: ChangeEvent) => void; ended: () => void; disposed: boolean }[] = [];
  const deps = {
    head: vi.fn(() => Promise.resolve(head)),
    check: vi.fn((): Promise<"ok" | "ended" | "lost"> => Promise.resolve(check)),
    subscribe: vi.fn((after: number, on: { next: (e: ChangeEvent) => void; ended: () => void }) => {
      const s = { after, ...on, disposed: false };
      subs.push(s);
      return () => void (s.disposed = true);
    }),
  };
  return { deps, subs, setHead: (h: number | null) => deps.head.mockResolvedValue(h) };
}

const flush = () => vi.advanceTimersByTimeAsync(0);

beforeEach(() => {
  vi.useFakeTimers();
  lastSeq.set(null);
});
afterEach(() => vi.useRealTimers());

describe("followChanges", () => {
  it("the first run subscribes after the hub's head, never from 0; events advance the last seen Seq", async () => {
    const f = feed(4200);
    followChanges(f.deps);
    await flush();
    expect(f.subs.map((s) => s.after)).toEqual([4200]);
    f.subs[0]!.next(ev(4201));
    expect(lastSeq.get()).toBe(4201);
  });

  it("a later run (after a sign-in) goes on from the last seen Seq without asking the head", async () => {
    lastSeq.set(77);
    const f = feed(9000);
    followChanges(f.deps);
    await flush();
    expect(f.subs.map((s) => s.after)).toEqual([77]);
    expect(f.deps.head).not.toHaveBeenCalled();
  });

  it("truncated: the head is read again and the subscription starts after it", async () => {
    const f = feed(100);
    followChanges(f.deps);
    await flush();
    f.setHead(950);
    f.subs[0]!.next(ev(300, true));
    await flush();
    expect(f.subs.map((s) => s.after)).toEqual([100, 950]);
    expect(f.subs[0]!.disposed).toBe(true);
    expect(lastSeq.get()).toBe(950);
  });

  it("an end nobody asked for is a session check at once; a good session subscribes again from the last Seq", async () => {
    const f = feed(10);
    followChanges(f.deps);
    await flush();
    f.subs[0]!.next(ev(12));
    f.subs[0]!.ended();
    await flush();
    expect(f.deps.check).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(restartAfterMs);
    expect(f.subs.map((s) => s.after)).toEqual([10, 12]);
  });

  it("an end with the session gone: the check raises the banner, nothing subscribes again", async () => {
    const f = feed(10, "ended");
    followChanges(f.deps);
    await flush();
    f.subs[0]!.ended();
    await vi.advanceTimersByTimeAsync(restartAfterMs * 5);
    expect(f.deps.check).toHaveBeenCalledTimes(1);
    expect(f.subs).toHaveLength(1);
  });

  it("an end while the hub does not answer: asked again until it does, then subscribed again", async () => {
    const f = feed(10, "lost");
    followChanges(f.deps);
    await flush();
    f.subs[0]!.ended();
    await vi.advanceTimersByTimeAsync(restartAfterMs * 3);
    expect(f.subs).toHaveLength(1);
    expect(f.deps.check.mock.calls.length).toBeGreaterThan(2);
    f.deps.check.mockResolvedValue("ok");
    await vi.advanceTimersByTimeAsync(restartAfterMs * 2);
    expect(f.subs.map((s) => s.after)).toEqual([10, 10]);
  });

  it("no head yet (the hub did not answer): no subscription from 0; the head is asked again", async () => {
    const f = feed(null);
    followChanges(f.deps);
    await flush();
    expect(f.subs).toHaveLength(0);
    f.setHead(55);
    await vi.advanceTimersByTimeAsync(restartAfterMs);
    expect(f.subs.map((s) => s.after)).toEqual([55]);
  });

  it("stopping ends the subscription and cancels a pending restart", async () => {
    const f = feed(10);
    const stop = followChanges(f.deps);
    await flush();
    f.subs[0]!.ended();
    await flush();
    stop();
    await vi.advanceTimersByTimeAsync(restartAfterMs);
    expect(f.subs).toHaveLength(1);
    expect(f.subs[0]!.disposed).toBe(true);
  });

  it("every event goes to the change bus in the order it arrives, truncated ones too", async () => {
    const f = feed(10);
    const seen: ChangeEvent[] = [];
    const off = changeBus.on((e) => seen.push(e));
    followChanges(f.deps);
    await flush();
    const events = [ev(11), ev(12), ev(13, true)];
    events.forEach((e) => f.subs[0]!.next(e));
    off();
    expect(seen).toEqual(events);
  });
});

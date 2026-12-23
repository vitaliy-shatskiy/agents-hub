import { afterEach, describe, expect, it, vi } from "vitest";
import type { ChangeEvent } from "./changes";
import { changeBus } from "./changeBus";

const ev = (seq: number, truncated = false): ChangeEvent => ({ seq, truncated, entity: "task", entityId: seq, op: "update", at: null, agent: null, session: null });

const stops: (() => void)[] = [];
const listen = (fn: (e: ChangeEvent) => void) => {
  const stop = changeBus.on(fn);
  stops.push(stop);
  return stop;
};
afterEach(() => {
  stops.splice(0).forEach((s) => s());
  vi.restoreAllMocks();
});

describe("changeBus", () => {
  it("two listeners get every event, in order", () => {
    const a: number[] = [];
    const b: number[] = [];
    listen((e) => a.push(e.seq));
    listen((e) => b.push(e.seq));
    [ev(1), ev(2), ev(3, true)].forEach((e) => changeBus.emit(e));
    expect(a).toEqual([1, 2, 3]);
    expect(b).toEqual([1, 2, 3]);
  });

  it("an unsubscribed listener gets none", () => {
    const seen: number[] = [];
    const stop = listen((e) => seen.push(e.seq));
    changeBus.emit(ev(1));
    stop();
    changeBus.emit(ev(2));
    expect(seen).toEqual([1]);
  });

  it("a throwing listener does not stop the others", () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    const seen: number[] = [];
    listen(() => {
      throw new Error("boom");
    });
    listen((e) => seen.push(e.seq));
    changeBus.emit(ev(7));
    expect(seen).toEqual([7]);
  });

  it("a listener that unsubscribes itself while being told does not skip the next one", () => {
    const seen: string[] = [];
    const stop = listen(() => {
      seen.push("a");
      stop();
    });
    listen(() => seen.push("b"));
    changeBus.emit(ev(1));
    changeBus.emit(ev(2));
    expect(seen).toEqual(["a", "b", "b"]);
  });
});

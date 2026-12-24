// @vitest-environment jsdom
import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defaultFactsFilter } from "@agentshub/core/facts/filter";
import type { ChangedFact } from "@agentshub/core/facts/live";
import { changeBus } from "../shell/changeBus";
import type { ChangeEvent } from "../shell/changes";
import { fakeHub } from "../tasks/fakeHub";
import { factsLiveEntities, useLiveFacts } from "./live";

const event = (seq: number, entity: string | null = "fact", truncated = false): ChangeEvent => ({
  seq,
  truncated,
  entity: truncated ? null : entity,
  entityId: truncated ? null : 7,
  op: truncated ? null : "update",
  at: truncated ? null : "2026-10-09T10:00:00Z",
  agent: null,
  session: null,
});

const fact = (n: number, supersededBy: string | null = null) => ({
  id: `F${n}`,
  rowId: n,
  displayId: `F-${n}`,
  type: "PROJECT",
  kind: null,
  text: `Fact ${n}`,
  why: null,
  howToApply: null,
  orgName: "Personal",
  work: false,
  project: null,
  source: { kind: "session", ref: null },
  verifiedAt: null,
  freshness: "FRESH",
  staleReasons: [],
  needsCheck: false,
  checkId: null,
  owner: "HUB",
  fileOwnedPath: null,
  cardCount: 0,
  cards: [],
  retireReason: null,
  supersededBy: supersededBy ? { id: supersededBy } : null,
});

const tree = {
  memoryCards: { totalCount: 0, items: [] },
  factCounts: { total: 0, byGroup: [], stale: 0, needsCheck: 0, conflicts: 0, fileOwned: 0, personalShown: 0, retired: 0 },
};

const answer = (untilSeq: number, ns: number[], truncated = false, superseded: Record<number, string> = {}) => ({
  data: {
    changedFacts: {
      untilSeq,
      truncated,
      facts: ns.map((n) => ({
        matches: n % 2 === 1,
        group: "OWN",
        orderKey: { stale: false, updatedAt: "2026-10-09T10:00:00.1234567Z", rowId: n, ordinal: n },
        fact: fact(n, superseded[n] ?? null),
      })),
    },
    ...tree,
  },
});

let hub: ReturnType<typeof fakeHub>;
const ranges = () => hub.named("LiveFactsQuery").map((c) => [c.variables.afterSeq, c.variables.untilSeq]);

beforeEach(() => {
  vi.useFakeTimers();
  hub = fakeHub({ LiveFactsQuery: (v) => answer(Number(v.untilSeq), [5]) });
});
afterEach(() => vi.useRealTimers());

function mount() {
  const onChanged = vi.fn<(c: ChangedFact[]) => void>();
  const onRefetch = vi.fn();
  renderHook(() => useLiveFacts({ filter: defaultFactsFilter("DEMO"), onChanged, onRefetch }), { wrapper: hub.wrapper });
  return { onChanged, onRefetch };
}

describe("useLiveFacts", () => {
  it("listens on fact, card-fact, conflict and memory-dir rows", () => {
    expect([...factsLiveEntities].sort()).toEqual(["card-fact", "conflict", "fact", "memory-dir"]);
  });

  it("a hidden reader asks nothing; shown again after a missed change, it reads again once", async () => {
    const onChanged = vi.fn<(c: ChangedFact[]) => void>();
    const onRefetch = vi.fn();
    const { rerender } = renderHook(({ enabled }) => useLiveFacts({ filter: defaultFactsFilter("DEMO"), onChanged, onRefetch, enabled }), {
      wrapper: hub.wrapper,
      initialProps: { enabled: false },
    });
    act(() => changeBus.emit(event(41, "task")));
    rerender({ enabled: true });
    rerender({ enabled: false });
    expect(onRefetch).not.toHaveBeenCalled();
    act(() => changeBus.emit(event(42)));
    await act(() => vi.advanceTimersByTimeAsync(400));
    expect(ranges()).toEqual([]);
    rerender({ enabled: true });
    expect(onRefetch).toHaveBeenCalledTimes(1);
    rerender({ enabled: true });
    act(() => changeBus.emit(event(43)));
    await act(() => vi.advanceTimersByTimeAsync(400));
    expect(ranges()).toEqual([[42, 43]]);
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  const hook = (first: { enabled: boolean; stale?: boolean }) => {
    const onChanged = vi.fn<(c: ChangedFact[]) => void>();
    const onRefetch = vi.fn();
    const { rerender } = renderHook(({ enabled, stale }: { enabled: boolean; stale?: boolean }) => useLiveFacts({ filter: { ...defaultFactsFilter("DEMO"), stale: stale ?? false }, onChanged, onRefetch, enabled }), {
      wrapper: hub.wrapper,
      initialProps: first,
    });
    return { onChanged, onRefetch, rerender };
  };

  it("events gathered while shown are not asked once the reader is hidden within the batch; shown again, it reads once", async () => {
    const { onChanged, onRefetch, rerender } = hook({ enabled: true });
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(100));
    rerender({ enabled: false });
    await act(() => vi.advanceTimersByTimeAsync(60_000));
    expect(ranges()).toEqual([]);
    expect(onRefetch).not.toHaveBeenCalled();
    rerender({ enabled: true });
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("a failed request is not tried again while hidden; shown again, it reads once and the next event is asked at once", async () => {
    let down = true;
    hub = fakeHub({ LiveFactsQuery: (v) => (down ? new Response("down", { status: 502 }) : answer(Number(v.untilSeq), [5])) });
    const { onRefetch, rerender } = hook({ enabled: true });
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(ranges()).toEqual([[40, 41]]);
    rerender({ enabled: false });
    await act(() => vi.advanceTimersByTimeAsync(120_000));
    expect(ranges()).toEqual([[40, 41]]);
    down = false;
    rerender({ enabled: true });
    expect(onRefetch).toHaveBeenCalledTimes(1);
    // The failures are forgotten with the range: the next batch waits 250 ms, not a backed-off retry.
    act(() => changeBus.emit(event(50)));
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(ranges()).toEqual([
      [40, 41],
      [49, 50],
    ]);
    expect(onRefetch).toHaveBeenCalledTimes(1);
  });

  it("a filter change while hidden is the read: what was missed before it asks for no second one when shown", () => {
    const { onRefetch, rerender } = hook({ enabled: false });
    act(() => changeBus.emit(event(42)));
    rerender({ enabled: false, stale: true });
    rerender({ enabled: true, stale: true });
    expect(onRefetch).not.toHaveBeenCalled();
    rerender({ enabled: false, stale: true });
    act(() => changeBus.emit(event(43)));
    rerender({ enabled: true, stale: true });
    expect(onRefetch).toHaveBeenCalledTimes(1);
  });

  it("three bus events within 250 ms send one changedFacts call for their range", async () => {
    const { onChanged } = mount();
    act(() => {
      changeBus.emit(event(41));
      changeBus.emit(event(42, "card-fact"));
    });
    await act(() => vi.advanceTimersByTimeAsync(100));
    act(() => changeBus.emit(event(43, "conflict")));
    await act(() => vi.advanceTimersByTimeAsync(400));
    expect(ranges()).toEqual([[40, 43]]);
    const sent = hub.named("LiveFactsQuery")[0]!.variables;
    expect(sent.filter).toMatchObject({ scope: { project: "DEMO" }, personal: true, includeRetired: false });
    expect(sent.scope).toEqual({ project: "DEMO" });
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it("the batch goes out 250 ms after the first event, not before", async () => {
    mount();
    act(() => changeBus.emit(event(41, "memory-dir")));
    await act(() => vi.advanceTimersByTimeAsync(249));
    expect(ranges()).toEqual([]);
    await act(() => vi.advanceTimersByTimeAsync(1));
    expect(ranges()).toEqual([[40, 41]]);
  });

  it("a task row sends no call", async () => {
    const { onChanged, onRefetch } = mount();
    act(() => {
      changeBus.emit(event(41, "task"));
      changeBus.emit(event(42, "note"));
    });
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(ranges()).toEqual([]);
    expect(onChanged).not.toHaveBeenCalled();
    expect(onRefetch).not.toHaveBeenCalled();
  });

  it("hands each changed fact with its match, group, key and successor", async () => {
    hub = fakeHub({ LiveFactsQuery: (v) => answer(Number(v.untilSeq), [5, 6], false, { 6: "F9" }) });
    const { onChanged } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(onChanged.mock.calls[0]![0]).toEqual([
      { id: "F5", matches: true, group: "own", orderKey: { stale: false, updatedAt: "2026-10-09T10:00:00.1234567Z", rowId: 5, ordinal: 5 }, supersededBy: null },
      { id: "F6", matches: false, group: "own", orderKey: { stale: false, updatedAt: "2026-10-09T10:00:00.1234567Z", rowId: 6, ordinal: 6 }, supersededBy: "F9" },
    ]);
  });

  it("an answer that says truncated asks for a refetch", async () => {
    hub = fakeHub({ LiveFactsQuery: (v) => answer(Number(v.untilSeq), [5], true) });
    const { onChanged, onRefetch } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("a truncated bus event asks for a refetch and sends nothing", async () => {
    const { onRefetch } = mount();
    act(() => {
      changeBus.emit(event(41));
      changeBus.emit(event(50, null, true));
    });
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(ranges()).toEqual([]);
  });

  it("truncated -> onRefetch: an early stop (a short untilSeq) is a refetch, never a follow-up range", async () => {
    hub = fakeHub({ LiveFactsQuery: () => answer(42, [41], true) });
    const { onChanged, onRefetch } = mount();
    act(() => {
      changeBus.emit(event(41));
      changeBus.emit(event(45));
    });
    await act(() => vi.advanceTimersByTimeAsync(1_000));
    expect(ranges()).toEqual([[40, 45]]);
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("events while a request is out go in the next one, after it answers", async () => {
    let first = true;
    hub = fakeHub({
      LiveFactsQuery: (v) => {
        if (first) {
          first = false;
          changeBus.emit(event(47));
        }
        return answer(Number(v.untilSeq), [5]);
      },
    });
    const { onChanged } = mount();
    act(() => changeBus.emit(event(45)));
    await act(() => vi.advanceTimersByTimeAsync(1_000));
    expect(ranges()).toEqual([
      [44, 45],
      [46, 47],
    ]);
    expect(onChanged).toHaveBeenCalledTimes(2);
  });
});

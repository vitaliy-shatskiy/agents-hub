import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defaultFilter, type TaskFilter } from "@agentshub/core/tasks/filter";
import { changeBus } from "../shell/changeBus";
import type { ChangeEvent } from "../shell/changes";
import { newSession, session } from "../state";
import { deferred, fakeHub } from "./fakeHub";
import { pulseKinds, replayOf, useLiveTasks, type LiveCounts, type PulseKind } from "./live";

const event = (seq: number, entity: string | null = "task", truncated = false): ChangeEvent => ({
  seq,
  truncated,
  entity: truncated ? null : entity,
  entityId: truncated ? null : 7,
  op: truncated ? null : "update",
  at: truncated ? null : "2026-10-09T10:00:00Z",
  agent: null,
  session: null,
});

const task = (n: number, status = "OPEN") => ({
  id: `VGFzazo${n}`,
  rowId: n,
  displayId: `DEMO-${n}`,
  type: "task",
  title: `Task ${n}`,
  status,
  storedStatus: status,
  isBlocked: false,
  priority: "P2",
  size: null,
  hours: null,
  labels: [],
  waitingForOwner: false,
  deferUntil: null,
  dueAt: null,
  revision: 3,
  work: false,
  createdAt: "2026-10-01T10:00:00Z",
  updatedAt: "2026-10-09T10:00:00Z",
  project: { id: "UHJvamVjdDpERU1P", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
  stats: { lastChange: { at: "2026-10-09T10:00:00Z", agent: "owner", session: null } },
});

const liveAnswer = (untilSeq: number, truncated = false) => ({
  data: {
    changedTasks: {
      untilSeq,
      truncated,
      tasks: [
        { matches: true, task: task(5) },
        { matches: false, task: task(6, "DONE") },
      ],
    },
    taskCounts: {
      total: 12,
      byStatus: [
        { status: "OPEN", count: 11 },
        { status: "DONE", count: 1 },
      ],
      byBoardColumn: [
        { status: "OPEN", count: 11 },
        { status: "DONE", count: 1 },
      ],
    },
    viewCounts: [
      { view: "waiting", count: 2 },
      { view: "ready", count: 4 },
    ],
    waitingForMe: { totalCount: 2 },
  },
});

const answerOf = (untilSeq: number, ns: number[]) => {
  const a = liveAnswer(untilSeq);
  return { data: { ...a.data, changedTasks: { untilSeq, truncated: false, tasks: ns.map((n) => ({ matches: true, task: { ...task(n), id: `T${n}` } })) } } };
};

const signInAgain = () =>
  act(() => {
    session.set("expired");
    newSession("signedIn");
  });

const ranges = () => hub.named("LiveTasksQuery").map((c) => [c.variables.afterSeq, c.variables.untilSeq]);

let hub: ReturnType<typeof fakeHub>;
beforeEach(() => {
  vi.useFakeTimers();
  hub = fakeHub({ LiveTasksQuery: (v) => liveAnswer(Number(v.untilSeq)) });
});
afterEach(() => vi.useRealTimers());

function mount() {
  const onChanged = vi.fn();
  const onRefetch = vi.fn();
  renderHook(() => useLiveTasks({ filter: defaultFilter("DEMO"), scope: { projects: ["DEMO"], org: "all" }, onChanged, onRefetch }), { wrapper: hub.wrapper });
  return { onChanged, onRefetch };
}

describe("useLiveTasks", () => {
  it("three events within 250 ms send one request for their range and hand rows and counts of that answer at once", async () => {
    const { onChanged } = mount();
    act(() => {
      changeBus.emit(event(41));
      changeBus.emit(event(42, "note"));
    });
    await act(() => vi.advanceTimersByTimeAsync(100));
    act(() => changeBus.emit(event(43, "task-label")));
    await act(() => vi.advanceTimersByTimeAsync(400));
    const sent = hub.named("LiveTasksQuery");
    expect(sent).toHaveLength(1);
    expect(sent[0]!.variables).toMatchObject({ afterSeq: 40, untilSeq: 43, projects: ["DEMO"], org: "ALL" });
    expect(sent[0]!.variables.filter).toMatchObject({ projects: ["DEMO"] });
    expect(onChanged).toHaveBeenCalledTimes(1);
    const [changed, counts] = onChanged.mock.calls[0] as [{ id: string; matches: boolean; sort: { number: number } }[], LiveCounts];
    expect(changed.map((c) => [c.id, c.matches, c.sort.number])).toEqual([
      ["VGFzazo5", true, 5],
      ["VGFzazo6", false, 6],
    ]);
    expect(counts.total).toBe(12);
    expect(counts.byStatus.open).toBe(11);
    expect(counts.byStatus.blocked).toBe(0);
    expect(counts.views.waiting).toBe(2);
    expect(counts.views.recent).toBe(0);
    expect(counts.waiting).toBe(2);
  });

  it("a truncated event asks for a refetch and sends nothing", async () => {
    const { onChanged, onRefetch } = mount();
    act(() => {
      changeBus.emit(event(41));
      changeBus.emit(event(50, null, true));
    });
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(hub.named("LiveTasksQuery")).toHaveLength(0);
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("an answer that says truncated asks for a refetch", async () => {
    hub = fakeHub({ LiveTasksQuery: (v) => liveAnswer(Number(v.untilSeq), true) });
    const { onChanged, onRefetch } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(onRefetch).toHaveBeenCalledTimes(1);
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("a fact row changes nothing", async () => {
    const { onChanged, onRefetch } = mount();
    act(() => changeBus.emit(event(41, "fact")));
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(hub.calls).toHaveLength(0);
    expect(onChanged).not.toHaveBeenCalled();
    expect(onRefetch).not.toHaveBeenCalled();
  });

  it("events during a request go in the next one, after it", async () => {
    mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(260));
    act(() => changeBus.emit(event(44)));
    await act(() => vi.advanceTimersByTimeAsync(500));
    expect(hub.named("LiveTasksQuery").map((c) => [c.variables.afterSeq, c.variables.untilSeq])).toEqual([
      [40, 41],
      [43, 44],
    ]);
  });
});

describe("useLiveTasks - scope and failures", () => {
  it("an answer to a request sent for the old scope is dropped", async () => {
    const held = deferred<unknown>();
    hub = fakeHub({ LiveTasksQuery: () => held.promise });
    const onChanged = vi.fn();
    type P = { filter: TaskFilter; projects: string[] | null };
    const initialProps: P = { filter: defaultFilter("DEMO"), projects: ["DEMO"] };
    const { rerender } = renderHook((p: P) => useLiveTasks({ filter: p.filter, scope: { projects: p.projects, org: "all" }, onChanged, onRefetch: () => undefined }), {
      wrapper: hub.wrapper,
      initialProps,
    });
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(hub.named("LiveTasksQuery")).toHaveLength(1);
    rerender({ filter: defaultFilter(null), projects: null });
    await actAsync(() => held.resolve(liveAnswer(41)));
    await act(() => vi.advanceTimersByTimeAsync(10));
    expect(onChanged).not.toHaveBeenCalled();
  });

  it("a failed request is tried again after 250 ms, then 500 ms, with its range; an answer resets the wait", async () => {
    let fails = 2;
    hub = fakeHub({ LiveTasksQuery: (v) => (fails-- > 0 ? new Response("down", { status: 502 }) : liveAnswer(Number(v.untilSeq))) });
    const { onChanged } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(hub.named("LiveTasksQuery")).toHaveLength(1);
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(hub.named("LiveTasksQuery")).toHaveLength(2);
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(hub.named("LiveTasksQuery")).toHaveLength(2);
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(hub.named("LiveTasksQuery").map((c) => [c.variables.afterSeq, c.variables.untilSeq])).toEqual([
      [40, 41],
      [40, 41],
      [40, 41],
    ]);
    expect(onChanged).toHaveBeenCalledTimes(1);
    act(() => changeBus.emit(event(42)));
    await act(() => vi.advanceTimersByTimeAsync(260));
    expect(hub.named("LiveTasksQuery")).toHaveLength(4);
  });

  it("a 401 pauses the hook; the next sign-in resumes it with the refused range and the events since", async () => {
    let refuse = true;
    hub = fakeHub({ LiveTasksQuery: (v) => (refuse ? new Response(null, { status: 401 }) : liveAnswer(Number(v.untilSeq))) });
    const { onChanged } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(hub.named("LiveTasksQuery")).toHaveLength(1);
    act(() => changeBus.emit(event(42)));
    await act(() => vi.advanceTimersByTimeAsync(60_000));
    expect(hub.named("LiveTasksQuery")).toHaveLength(1);
    refuse = false;
    signInAgain();
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(ranges()).toEqual([
      [40, 41],
      [40, 42],
    ]);
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it("a 401 to a request sent before the latest sign-in is the replaced session's: its range goes again", async () => {
    const held = deferred<unknown>();
    let n = 0;
    hub = fakeHub({ LiveTasksQuery: (v) => (n++ === 0 ? held.promise : liveAnswer(Number(v.untilSeq))) });
    const { onChanged } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    signInAgain();
    await actAsync(() => held.resolve(new Response(null, { status: 401 })));
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(ranges()).toEqual([
      [40, 41],
      [40, 41],
    ]);
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it("an answer to a request sent before the latest sign-in is dropped and its range asked again", async () => {
    const held = deferred<unknown>();
    let n = 0;
    hub = fakeHub({ LiveTasksQuery: (v) => (n++ === 0 ? held.promise : liveAnswer(Number(v.untilSeq))) });
    const { onChanged } = mount();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    signInAgain();
    await actAsync(() => held.resolve(liveAnswer(41)));
    expect(onChanged).not.toHaveBeenCalled();
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(ranges()).toEqual([
      [40, 41],
      [40, 41],
    ]);
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it("unmounted while paused, a sign-in sends nothing", async () => {
    hub = fakeHub({ LiveTasksQuery: () => new Response(null, { status: 401 }) });
    const { unmount } = renderHook(() => useLiveTasks({ filter: defaultFilter("DEMO"), scope: { projects: ["DEMO"], org: "all" }, onChanged: vi.fn(), onRefetch: vi.fn() }), {
      wrapper: hub.wrapper,
    });
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    unmount();
    signInAgain();
    await act(() => vi.advanceTimersByTimeAsync(1_000));
    expect(hub.named("LiveTasksQuery")).toHaveLength(1);
  });
});

describe("useLiveTasks - the live key (sign-in, scope, filter)", () => {
  type P = { filter: TaskFilter };
  function mountFiltered(onChanged = vi.fn()) {
    const r = renderHook((p: P) => useLiveTasks({ filter: p.filter, scope: { projects: ["DEMO"], org: "all" }, onChanged, onRefetch: () => undefined }), {
      wrapper: hub.wrapper,
      initialProps: { filter: defaultFilter("DEMO") },
    });
    return { ...r, onChanged };
  }
  const readyOnly = (): TaskFilter => ({ ...defaultFilter("DEMO"), readyOnly: true });

  it("an answer to a request sent for the old filter is dropped and its range asked again under the new one", async () => {
    const held = deferred<unknown>();
    let n = 0;
    hub = fakeHub({ LiveTasksQuery: (v) => (n++ === 0 ? held.promise : liveAnswer(Number(v.untilSeq))) });
    const { rerender, onChanged } = mountFiltered();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    rerender({ filter: readyOnly() });
    await actAsync(() => held.resolve(liveAnswer(41)));
    expect(onChanged).not.toHaveBeenCalled();
    await act(() => vi.advanceTimersByTimeAsync(300));
    const sent = hub.named("LiveTasksQuery");
    expect(ranges()).toEqual([
      [40, 41],
      [40, 41],
    ]);
    expect(sent[0]!.variables.filter).toMatchObject({ readyOnly: false });
    expect(sent[1]!.variables.filter).toMatchObject({ readyOnly: true });
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it("a failed request for the old filter keeps its range for the new one", async () => {
    const held = deferred<unknown>();
    let n = 0;
    hub = fakeHub({ LiveTasksQuery: (v) => (n++ === 0 ? held.promise : liveAnswer(Number(v.untilSeq))) });
    const { rerender, onChanged } = mountFiltered();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    rerender({ filter: readyOnly() });
    await actAsync(() => held.resolve(new Response("down", { status: 502 })));
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(ranges()).toEqual([
      [40, 41],
      [40, 41],
    ]);
    expect(onChanged).toHaveBeenCalledTimes(1);
  });

  it("a filter change starts the pulse cap's second afresh: rows handed out for the old filter are never traced", async () => {
    let base = 0;
    hub = fakeHub({
      LiveTasksQuery: (v) =>
        answerOf(
          Number(v.untilSeq),
          [1, 2, 3, 4, 5, 6].map((i) => base + i),
        ),
    });
    const { rerender, onChanged } = mountFiltered();
    act(() => changeBus.emit(event(41)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(onChanged).toHaveBeenCalledTimes(1);
    base = 10;
    rerender({ filter: readyOnly() });
    act(() => changeBus.emit(event(42)));
    await act(() => vi.advanceTimersByTimeAsync(300));
    expect(onChanged).toHaveBeenCalledTimes(2);
    const pulse = onChanged.mock.calls[1]![2] as Record<string, string>;
    expect(Object.keys(pulse).sort()).toEqual([11, 12, 13, 14, 15, 16].map((i) => `T${i}`).sort());
    expect(new Set(Object.values(pulse))).toEqual(new Set(["pulse"]));
  });
});

describe("replayOf", () => {
  it("a replay merges the same rows and counts, draws no fill, the edge only under a minute, then nothing", () => {
    const b = { changed: [], counts: {} as LiveCounts, pulse: { a: "pulse", b: "trace" } as Record<string, PulseKind>, replay: false, at: 1_000 };
    const fresh = replayOf(b, 1_000 + 59_999);
    expect(fresh).toMatchObject({ replay: true, at: 1_000, pulse: { a: "trace", b: "trace" } });
    expect(fresh.changed).toBe(b.changed);
    expect(fresh.counts).toBe(b.counts);
    expect(replayOf(b, 1_000 + 60_000).pulse).toEqual({});
    expect(b.pulse).toEqual({ a: "pulse", b: "trace" });
  });
});

describe("pulseKinds", () => {
  it("up to 10 rows in a second pulse, more get the edge only (D188)", () => {
    const ten = Array.from({ length: 10 }, (_, i) => `t${i}`);
    const a = pulseKinds([], ten, 1_000);
    expect(Object.values(a.kinds)).toEqual(Array(10).fill("pulse"));
    const b = pulseKinds(a.recent, ["t10"], 1_500);
    // Over the cap every row of that second gets the edge only, those handed out before too.
    expect(Object.keys(b.kinds).sort()).toEqual([...ten, "t10"].sort());
    expect(new Set(Object.values(b.kinds))).toEqual(new Set(["trace"]));
    const c = pulseKinds(b.recent, ["t11"], 2_600);
    expect(c.kinds).toEqual({ t11: "pulse" });
  });
});

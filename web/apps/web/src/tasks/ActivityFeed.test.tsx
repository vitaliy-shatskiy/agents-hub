import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { startTransition, useState } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { TaskFilter } from "@agentshub/core/tasks/filter";
import { ActivityFeed, describe as describeItem, summary, type Item } from "./ActivityFeed";
import { deferred, fakeHub } from "./fakeHub";
import type { LiveBatch } from "./live";

const filter = { projects: null, org: "all" } as unknown as TaskFilter;
const inOrg = (org: string) => ({ projects: null, org }) as unknown as TaskFilter;

interface Spec {
  seq: number;
  at?: string;
  agent?: string | null;
  kind?: string;
  op?: string;
  text?: string | null;
  cause?: string | null;
  changes?: { field: string; from: string | null; to: string | null }[];
  id?: string | null;
  session?: string | null;
}
const node = (s: Spec) => ({
  id: `A${s.seq}`,
  taskDisplayId: s.id === undefined ? "DEMO-142" : s.id,
  entry: {
    seq: s.seq,
    kind: s.kind ?? "task",
    op: s.op ?? "update",
    text: s.text ?? null,
    cause: s.cause ?? null,
    by: { at: s.at ?? "2026-10-10T08:55:00Z", agent: s.agent === undefined ? "claude" : s.agent, session: s.session ?? null },
    changes: s.changes ?? [{ field: "status", from: "open", to: "done" }],
  },
});
const page = (nodes: Spec[], next: string | null = null) => ({
  data: {
    activity: {
      edges: nodes.map((n) => ({ cursor: `c${n.seq}`, node: node(n) })),
      pageInfo: { hasNextPage: next !== null, hasPreviousPage: false, startCursor: nodes.length > 0 ? `c${nodes[0]!.seq}` : null, endCursor: next },
    },
  },
});

const feedHub = (answer: (v: Record<string, unknown>) => unknown) => fakeHub({ ActivityFeedQuery: answer, ActivityFeedPageQuery: answer, ActivityFeedSyncQuery: answer });
const reads = (hub: ReturnType<typeof fakeHub>) => hub.calls.filter((c) => c.name.startsWith("ActivityFeed"));

function fakeLive() {
  const on = new Set<(b: LiveBatch) => void>();
  const refetch = new Set<() => void>();
  return {
    feed: {
      on: (fn: (b: LiveBatch) => void) => {
        on.add(fn);
        return () => void on.delete(fn);
      },
      onRefetch: (fn: () => void) => {
        refetch.add(fn);
        return () => void refetch.delete(fn);
      },
    },
    replay: () => act(() => void [...on].forEach((fn) => fn({ changed: [], counts: {} as never, pulse: {}, replay: true, at: Date.now() }))),
    refetch: () => act(() => void [...refetch].forEach((fn) => fn())),
    answer: () => act(() => void [...on].forEach((fn) => fn({ changed: [], counts: {} as never, pulse: {}, replay: false, at: Date.now() }))),
  };
}

const lines = () => within(screen.getByRole("list", { name: "Task changes" })).getAllByRole("listitem");
const scroller = () => screen.getByRole("region", { name: "Task changes" });
const scrollTo = (top: number) => {
  const el = scroller();
  Object.defineProperty(el, "scrollHeight", { configurable: true, value: 5000 });
  Object.defineProperty(el, "clientHeight", { configurable: true, value: 300 });
  el.scrollTop = top;
  fireEvent.scroll(el);
};

beforeEach(() => vi.useFakeTimers({ toFake: ["Date"] }));
afterEach(() => vi.useRealTimers());

describe("ActivityFeed", () => {
  it("relative time with absolute tooltip", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const hub = feedHub(() =>
      page([
        { seq: 5, at: new Date(2026, 9, 10, 11, 55, 0).toISOString() },
        { seq: 4, at: new Date(2026, 9, 10, 9, 0, 0).toISOString(), agent: null, kind: "note", op: "create", text: "hello", changes: [] },
        { seq: 3, at: new Date(2026, 9, 8, 8, 5, 7).toISOString(), kind: "label", op: "create", text: "+needs-owner", id: "DEMO-9", changes: [] },
      ]),
    );
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 status open → done");
    const [a, b, c] = lines();
    expect(within(a!).getByText("5 min ago").getAttribute("title")).toBe("10.10.2026 11:55");
    expect(within(b!).getByText("3 h ago").getAttribute("title")).toBe("10.10.2026 09:00");
    expect(within(b!).getByText("note on DEMO-142")).toBeTruthy();
    expect(within(b!).getByText("owner")).toBeTruthy();
    expect(within(c!).getByText("08.10.2026 08:05").getAttribute("title")).toBe("08.10.2026 08:05");
    expect(within(c!).getByText("+needs-owner on DEMO-9")).toBeTruthy();
    expect(within(a!).getByText("claude")).toBeTruthy();
    expect(reads(hub)).toHaveLength(1);
  });

  it("new events prepend at top, pill when scrolled", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let newest = [{ seq: 2 }, { seq: 1, changes: [{ field: "priority", from: "P2", to: "P1" }] }] as Spec[];
    const hub = feedHub(() => page(newest));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 priority P2 → P1");
    expect(lines()).toHaveLength(2);

    newest = [{ seq: 3, kind: "note", op: "create", text: "n", changes: [] }, ...newest];
    live.answer();
    await waitFor(() => expect(lines()).toHaveLength(3));
    expect(lines()[0]!.textContent).toContain("note on DEMO-142");
    expect(screen.queryByRole("button", { name: /new$/ })).toBeNull();

    scrollTo(120);
    newest = [{ seq: 5, id: "DEMO-9", kind: "label", op: "create", text: "+needs-owner", changes: [] }, { seq: 4, id: "DEMO-7", kind: "note", op: "create", text: "m", changes: [] }, ...newest];
    live.answer();
    const pill = await screen.findByRole("button", { name: "2 new" });
    expect(lines()).toHaveLength(3);
    expect(lines()[0]!.textContent).toContain("note on DEMO-142");
    expect(screen.queryByRole("alert")).toBeNull();

    await userEvent.setup({ advanceTimers: vi.advanceTimersByTime }).click(pill);
    expect(lines()).toHaveLength(5);
    expect(lines()[0]!.textContent).toContain("+needs-owner on DEMO-9");
    expect(lines()[1]!.textContent).toContain("note on DEMO-7");
    expect(scroller().scrollTop).toBe(0);
    expect(screen.queryByRole("button", { name: /new$/ })).toBeNull();
    expect(hub.calls.every((c) => c.name.startsWith("ActivityFeed"))).toBe(true);
  });

  it("returning to the top by hand shows the held events too", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let newest: Spec[] = [{ seq: 1 }];
    const hub = feedHub(() => page(newest));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 status open → done");
    scrollTo(200);
    newest = [{ seq: 2, id: "DEMO-8" }, ...newest];
    live.answer();
    await screen.findByRole("button", { name: "1 new" });
    scrollTo(0);
    await waitFor(() => expect(screen.queryByRole("button", { name: /new$/ })).toBeNull());
    expect(lines()).toHaveLength(2);
  });

  it("paged by 50", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const first = Array.from({ length: 50 }, (_, i) => ({ seq: 120 - i }));
    const second = Array.from({ length: 50 }, (_, i) => ({ seq: 70 - i }));
    const hub = feedHub((v) => (v.after === null ? page(first, "c70") : page(second, null)));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(50));
    expect(hub.named("ActivityFeedQuery")[0]!.variables).toMatchObject({ first: 50, after: null, projects: null, org: "ALL", author: null });

    scrollTo(4700);
    scrollTo(4710);
    await waitFor(() => expect(lines()).toHaveLength(100));
    expect(reads(hub)).toHaveLength(2);
    expect(hub.named("ActivityFeedPageQuery")[0]!.variables).toMatchObject({ first: 50, after: "c70", org: "ALL" });
    expect(screen.queryByRole("button", { name: "Show earlier changes" })).toBeNull();
  });

  /** Cursor `c<seq>` = rows older than seq, 50 a page, as the hub. */
  const serve = (all: () => Spec[]) => (v: Record<string, unknown>) => {
    const rows = all();
    const size = Number(v.first);
    const from = v.after === null ? 0 : rows.findIndex((r) => r.seq < Number(String(v.after).slice(1)));
    const slice = rows.slice(from, from + size);
    const more = from + size < rows.length;
    return page(slice, more ? `c${slice[slice.length - 1]!.seq}` : null);
  };
  const burst = (from: number, count: number): Spec[] => Array.from({ length: count }, (_, i) => ({ seq: from + count - 1 - i, id: "DEMO-8" }));

  it("60 live events while scrolled wait behind the pill; the feed is not read again from the top", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let all: Spec[] = [{ seq: 2 }, { seq: 1 }];
    const hub = feedHub(serve(() => all));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    const list = scroller();
    scrollTo(120);
    all = [...burst(3, 60), ...all];
    live.answer();
    await screen.findByRole("button", { name: "60 new" });
    expect(lines()).toHaveLength(2);
    expect(scroller()).toBe(list); // Not remounted: no skeleton, the scroll position stays.
    expect(scroller().scrollTop).toBe(120);
    // The burst is followed down by cursor to the rows held: two reads after the first page.
    expect(reads(hub).map((c) => c.variables.after)).toEqual([null, null, "c13"]);
    await userEvent.setup({ advanceTimers: vi.advanceTimersByTime }).click(screen.getByRole("button", { name: "60 new" }));
    expect(lines()).toHaveLength(62);
    expect(lines()[0]!.getAttribute("data-seq")).toBe("62");
  });

  it("a gap at the top (capped backlog) reads the feed from the start, in place", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let all: Spec[] = [{ seq: 2 }, { seq: 1 }];
    const hub = feedHub(serve(() => all));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    const list = scroller();
    all = [...burst(3, 250), ...all];
    live.refetch();
    await waitFor(() => expect(hub.named("ActivityFeedQuery")).toHaveLength(2));
    await waitFor(() => expect(lines()).toHaveLength(50));
    expect(lines()[0]!.getAttribute("data-seq")).toBe("252");
    expect(scroller()).toBe(list);
    await waitFor(() => expect(screen.queryByRole("button", { name: /new/ })).toBeNull());
    expect(screen.getByRole("button", { name: "Show earlier changes" })).toBeTruthy();
  });

  it("a gap while scrolled is marked on the pill; its click and Home read the feed again", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let all: Spec[] = [{ seq: 2 }, { seq: 1 }];
    const hub = feedHub(serve(() => all));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    const list = scroller();
    scrollTo(120);
    all = [...burst(3, 250), ...all];
    live.answer();
    const pill = await screen.findByRole("button", { name: "200+ new, some missing: reload" });
    expect(lines()).toHaveLength(2);
    expect(hub.named("ActivityFeedQuery")).toHaveLength(1);
    await userEvent.setup({ advanceTimers: vi.advanceTimersByTime }).click(pill);
    await waitFor(() => expect(hub.named("ActivityFeedQuery")).toHaveLength(2));
    await waitFor(() => expect(lines()).toHaveLength(50));
    expect(lines()[0]!.getAttribute("data-seq")).toBe("252");
    expect(scroller()).toBe(list);
    expect(scroller().scrollTop).toBe(0);
    await waitFor(() => expect(screen.queryByRole("button", { name: /new/ })).toBeNull());

    scrollTo(120);
    all = [...burst(300, 250), ...all];
    live.answer();
    await screen.findByRole("button", { name: /some missing/ });
    fireEvent.keyDown(scroller(), { key: "Home" });
    await waitFor(() => expect(hub.named("ActivityFeedQuery")).toHaveLength(3));
    await waitFor(() => expect(lines()[0]!.getAttribute("data-seq")).toBe("549"));
    await waitFor(() => expect(screen.queryByRole("button", { name: /new/ })).toBeNull());
  });

  /** Holds the `held`-th live read until the test opens `gate`, so the page it lands on is checked before its rows
   * can appear. */
  const heldSync = (answer: (v: Record<string, unknown>) => unknown, held: number) => {
    const gate = deferred<void>();
    let n = 0;
    const handler = async (v: Record<string, unknown>) => {
      if (++n === held) await gate.promise;
      return answer(v);
    };
    return { handler, open: () => gate.resolve() };
  };

  it("a live answer while the feed is read again is looked at once the new first page is in", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let all: Spec[] = [{ seq: 2 }, { seq: 1 }];
    const answer = serve(() => all);
    const reread = deferred<unknown>();
    let firstPages = 0;
    // The refetch walks four pages; the fifth live read is the one the waiting answer sends.
    const sync = heldSync(answer, 5);
    const hub = fakeHub({ ActivityFeedQuery: (v) => (++firstPages === 2 ? reread.promise : answer(v)), ActivityFeedPageQuery: answer, ActivityFeedSyncQuery: sync.handler });
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    all = [...burst(3, 250), ...all];
    live.refetch();
    await waitFor(() => expect(hub.named("ActivityFeedQuery")).toHaveLength(2));
    expect(hub.named("ActivityFeedSyncQuery")).toHaveLength(4);
    const firstPage = answer(hub.named("ActivityFeedQuery")[1]!.variables);
    all = [{ seq: 253, id: "DEMO-9" }, ...all];
    live.answer();
    await actAsync(() => undefined);
    expect(hub.named("ActivityFeedSyncQuery")).toHaveLength(4);
    reread.resolve(firstPage);
    await waitFor(() => expect(hub.named("ActivityFeedSyncQuery")).toHaveLength(5));
    expect(lines()[0]!.getAttribute("data-seq")).toBe("252");
    sync.open();
    await waitFor(() => expect(lines()[0]!.getAttribute("data-seq")).toBe("253"));
    expect(lines()).toHaveLength(51);
  });

  it("a live answer that waited for the reload is looked at when the screen's live feed changes in the same commit", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let all: Spec[] = [{ seq: 2 }, { seq: 1 }];
    const answer = serve(() => all);
    const reread = deferred<unknown>();
    let firstPages = 0;
    // The scrolled answer walks four pages; the fifth live read is the one the waiting answer sends.
    const sync = heldSync(answer, 5);
    const hub = fakeHub({ ActivityFeedQuery: (v) => (++firstPages === 2 ? reread.promise : answer(v)), ActivityFeedPageQuery: answer, ActivityFeedSyncQuery: sync.handler });
    const live = fakeLive();
    const next = fakeLive();
    let setLive: (l: ReturnType<typeof fakeLive>["feed"]) => void = () => undefined;
    function Screen() {
      const [feed, set] = useState(live.feed);
      setLive = set;
      return <ActivityFeed filter={filter} live={feed} />;
    }
    render(<Screen />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    scrollTo(120);
    all = [...burst(3, 250), ...all];
    live.answer();
    await screen.findByRole("button", { name: /some missing/ });
    // Both in one event: one transition, one commit.
    act(() => {
      fireEvent.keyDown(scroller(), { key: "Home" });
      startTransition(() => setLive(next.feed));
    });
    await waitFor(() => expect(hub.named("ActivityFeedQuery")).toHaveLength(2));
    expect(hub.named("ActivityFeedSyncQuery")).toHaveLength(4);
    const firstPage = answer(hub.named("ActivityFeedQuery")[1]!.variables);
    all = [{ seq: 253, id: "DEMO-9" }, ...all];
    live.answer();
    await actAsync(() => undefined);
    expect(hub.named("ActivityFeedSyncQuery")).toHaveLength(4);
    reread.resolve(firstPage);
    await waitFor(() => expect(hub.named("ActivityFeedSyncQuery")).toHaveLength(5));
    expect(lines()[0]!.getAttribute("data-seq")).toBe("252");
    sync.open();
    await waitFor(() => expect(lines()[0]!.getAttribute("data-seq")).toBe("253"));
    expect(lines()).toHaveLength(51);
  });

  it("a burst of 100 rows at the top goes in at once, once", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let all: Spec[] = [{ seq: 2 }, { seq: 1 }];
    const hub = feedHub(serve(() => all));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    all = [...burst(3, 100), ...all];
    live.answer();
    await waitFor(() => expect(lines()).toHaveLength(102));
    expect(screen.queryByRole("button", { name: /new$/ })).toBeNull();
    expect(new Set(lines().map((l) => l.getAttribute("data-seq"))).size).toBe(102);
    live.answer();
    await waitFor(() => expect(reads(hub).length).toBeGreaterThan(4));
    expect(lines()).toHaveLength(102);
  });

  it("live answers during a read are coalesced into one more read", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const gate = deferred<unknown>();
    let count = 0;
    const hub = feedHub(() => (++count === 2 ? gate.promise : page([{ seq: 1 }])));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(1));
    live.answer();
    await waitFor(() => expect(count).toBe(2));
    live.answer();
    live.answer();
    live.answer();
    gate.resolve(page([{ seq: 1 }]));
    await waitFor(() => expect(count).toBe(3));
    await act(async () => {
      await Promise.resolve();
    });
    expect(count).toBe(3);
  });

  it("owner and agents filter reads the feed for that author", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const hub = feedHub((v) => page(v.author === "OWNER" ? [{ seq: 2, agent: "owner" }] : [{ seq: 2, agent: "owner" }, { seq: 1 }]));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(2));
    expect(screen.queryByRole("radiogroup")).toBeNull();
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    await user.click(screen.getByRole("button", { name: "Filter activity" }));
    expect((await screen.findByRole("menuitemradio", { name: "All" })).getAttribute("aria-checked")).toBe("true");
    const owner = screen.getByRole("menuitemradio", { name: "owner" });
    await user.click(owner);
    expect(screen.queryByRole("menu")).toBeNull();
    await waitFor(() => expect(lines()).toHaveLength(1));
    expect(reads(hub)[1]!.variables).toMatchObject({ author: "OWNER" });
  });

  it("a row is two lines: who, the session and the age; then the task's badge and what changed, without the id said twice", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const hub = feedHub(() =>
      page([
        { seq: 2, agent: "test-runner", session: "s:9c1e04b7", at: new Date(2026, 9, 10, 11, 59, 0).toISOString() },
        { seq: 1, agent: null, kind: "note", op: "create", changes: [] },
      ]),
    );
    render(<ActivityFeed filter={filter} live={fakeLive().feed} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 status open → done");
    const [a, b] = lines();
    expect([...a!.children].map((e) => e.className)).toEqual(["ah-act__head", "ah-act__what"]);
    const head = a!.querySelector(".ah-act__head")!;
    expect(head.querySelector(".ah-act__who")!.textContent).toBe("test-runner");
    expect(head.querySelector(".ah-session")!.textContent).toBe("s:9c1e04b7");
    expect(head.querySelector("time")!.textContent).toBe("1 min ago");
    const what = a!.querySelector(".ah-act__what")!;
    expect(what.getAttribute("title")).toBe("DEMO-142 status open → done");
    expect(what.querySelector(".ah-act__text")!.textContent).toBe("status open → done");
    expect(what.querySelector(".ah-project")!.textContent).toContain("DEMO-142");
    expect(b!.querySelector(".ah-session")).toBeNull();
    expect(b!.querySelector(".ah-act__text")!.textContent).toBe("note added");
    const island = screen.getByRole("region", { name: "Activity" });
    expect(within(island).getByRole("button", { name: "Pause live updates" }).getAttribute("aria-pressed")).toBe("false");
    expect(island.querySelector("[data-activity-footer]")!.textContent).toBe("Last 50 changes, all projects");
  });

  it("paused, a new event waits behind the badge at the top too; resuming shows it", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let newest = [{ seq: 1 }] as Spec[];
    const hub = feedHub(() => page(newest));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(1));
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime });
    await user.click(screen.getByRole("button", { name: "Pause live updates" }));
    newest = [{ seq: 2, kind: "note", op: "create", changes: [] }, ...newest];
    live.answer();
    await screen.findByRole("button", { name: "1 new" });
    expect(lines()).toHaveLength(1);
    await user.click(screen.getByRole("button", { name: "Resume live updates" }));
    await waitFor(() => expect(lines()).toHaveLength(2));
    expect(screen.queryByRole("button", { name: /new$/ })).toBeNull();
  });

  it("the second line's words: every kind without the task's id", () => {
    const of = (s: Spec) => summary(node(s) as unknown as Item);
    expect(of({ seq: 1, kind: "task", op: "create", changes: [] })).toBe("created");
    expect(of({ seq: 1, changes: [{ field: "priority", from: null, to: "P1" }] })).toBe("priority set to P1");
    expect(of({ seq: 1, changes: [{ field: "closedAt", from: null, to: "2026-10-10T09:05:00" }] })).toBe("closedAt set to 10.10.2026 09:05");
    expect(of({ seq: 1, kind: "label", op: "create", text: "+needs-owner", changes: [] })).toBe("label +needs-owner");
    expect(of({ seq: 1, kind: "link", op: "create", text: "blocks DEMO-143", changes: [] })).toBe("blocks DEMO-143");
    expect(of({ seq: 1, kind: "readiness", op: "blocked", cause: "DEMO-3", changes: [] })).toBe("became blocked by DEMO-3");
  });

  it("passes the list's organisation scope to the feed: WORK, PERSONAL, and a new one reads again", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const hub = feedHub(() => page([{ seq: 1 }]));
    const live = fakeLive();
    const { rerender } = render(<ActivityFeed filter={inOrg("work")} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(1));
    expect(reads(hub)[0]!.variables).toMatchObject({ org: "WORK" });
    rerender(<ActivityFeed filter={inOrg("personal")} live={live.feed} />);
    await waitFor(() => expect(reads(hub)).toHaveLength(2));
    expect(reads(hub)[1]!.variables).toMatchObject({ org: "PERSONAL" });
    await waitFor(() => expect(lines()).toHaveLength(1));
    live.answer();
    await waitFor(() => expect(reads(hub)).toHaveLength(3));
    expect(reads(hub)[2]!.variables).toMatchObject({ org: "PERSONAL" });
  });

  it("a replayed answer is no new event", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    const hub = feedHub(() => page([{ seq: 1 }]));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(lines()).toHaveLength(1));
    live.replay();
    await act(async () => {
      await Promise.resolve();
    });
    expect(reads(hub)).toHaveLength(1);
  });

  it("a failed first page says so and reads again on retry", async () => {
    vi.setSystemTime(new Date(2026, 9, 10, 12, 0, 0));
    let fail = true;
    const hub = feedHub(() => (fail ? { errors: [{ message: "boom" }] } : page([{ seq: 1 }])));
    const live = fakeLive();
    render(<ActivityFeed filter={filter} live={live.feed} />, { wrapper: hub.wrapper });
    await screen.findByText(/did not load/);
    fail = false;
    await userEvent.setup({ advanceTimers: vi.advanceTimersByTime }).click(screen.getByRole("button", { name: "Try again" }));
    await screen.findByText("DEMO-142 status open → done");
  });

  it("describes every kind in one line, a link outside the scope by its display id only", () => {
    const of = (s: Spec) => describeItem(node(s) as unknown as Item);
    expect(of({ seq: 1, kind: "task", op: "create", changes: [] })).toBe("DEMO-142 created");
    expect(of({ seq: 1, changes: [{ field: "description", from: "a".repeat(60), to: "b" }] })).toBe("DEMO-142 description edited");
    expect(of({ seq: 1, changes: [{ field: "size", from: null, to: "M" }] })).toBe("DEMO-142 size set to M");
    expect(of({ seq: 1, changes: [{ field: "dueAt", from: "2026-10-10", to: null }] })).toBe("DEMO-142 dueAt cleared");
    expect(of({ seq: 1, kind: "link", op: "create", text: "blocks DEMO-2", changes: [] })).toBe("DEMO-142 blocks DEMO-2");
    expect(of({ seq: 1, kind: "link", op: "update", text: "- blocks DEMO-2", changes: [] })).toBe("DEMO-142 no longer blocks DEMO-2");
    expect(of({ seq: 1, kind: "link", op: "create", text: "DEMO-3 blocks", id: "DEMO-9", changes: [] })).toBe("DEMO-3 blocks DEMO-9");
    expect(of({ seq: 1, kind: "readiness", op: "blocked", cause: "DEMO-3", changes: [] })).toBe("DEMO-142 became blocked by DEMO-3");
  });
});

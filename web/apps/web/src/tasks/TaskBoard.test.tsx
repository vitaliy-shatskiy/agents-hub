import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { parseTasksUrl, type TasksUrl } from "@agentshub/core/tasks/filter";
import type { DisplayStatus } from "@agentshub/core/tasks/vocab";
import { statusOrder } from "@agentshub/core/tasks/vocab";
import { navigate, placeOf } from "../routes";
import { changeBus } from "../shell/changeBus";
import { projectList } from "../shell/ProjectSwitcher";
import { waitingNow } from "../shell/WaitingCounter";
import { newSession, session } from "../state";
import { DeferDialog } from "./dialogs/DeferDialog";
import { StartBlockedDialog } from "./dialogs/StartBlockedDialog";
import { deferred, fakeHub, type HubHandlers } from "./fakeHub";
import type { LiveBatch, LiveCounts } from "./live";
import { closeTab, tabs } from "./tabs";
import { askFor, TaskBoard } from "./TaskBoard";
import { TasksScreen, type TasksPaneProps } from "./TasksScreen";

interface Row {
  id: string;
  code: string;
  title: string;
  status: DisplayStatus;
  stored: DisplayStatus;
  isBlocked: boolean;
  priority: string;
  revision: number;
  updatedAt: string;
}

const numberOf = (code: string) => Number(code.slice(code.lastIndexOf("-") + 1));
const stamp = (n: number) => `2026-10-09T10:${String(n % 60).padStart(2, "0")}:00Z`;
const row = (n: number, over: Partial<Row> = {}): Row => ({ id: `T${n}`, code: `DEMO-${n}`, title: `Task ${n}`, status: "open", stored: "open", isBlocked: false, priority: "P2", revision: 1, updatedAt: stamp(n), ...over });
/** A blocked task: `stored` open sits in blocked, in_progress (started) in the in-progress column. */
const blocked = (n: number, stored: "open" | "in_progress"): Row => row(n, { status: "blocked", stored, isBlocked: true, priority: "P1" });

let model: Row[];
let hidden: Set<string>;
let countsOf: (() => Partial<Record<DisplayStatus, number>>) | null;
let hub: ReturnType<typeof fakeHub>;
let conflict: boolean;
let tick = 0;

const boardColumnOf = (r: Row): DisplayStatus => (r.status === "blocked" && r.stored === "in_progress" ? "in_progress" : r.status);

function setOnServer(r: Row, to: DisplayStatus) {
  r.stored = to;
  r.status = r.isBlocked && (to === "open" || to === "in_progress") ? "blocked" : to;
  r.revision++;
  r.updatedAt = new Date(Date.UTC(2026, 9, 10, 12, 0, ++tick)).toISOString();
}
const onServer = (id: string) => model.find((r) => r.id === id)!;

const node = (r: Row) => ({
  __typename: "Task",
  id: r.id,
  rowId: numberOf(r.code),
  displayId: r.code,
  type: "task",
  title: r.title,
  status: r.status.toUpperCase(),
  storedStatus: r.stored.toUpperCase(),
  isBlocked: r.isBlocked,
  priority: r.priority,
  size: null,
  hours: null,
  labels: [],
  deferUntil: null,
  dueAt: null,
  revision: r.revision,
  work: false,
  waitingForOwner: false,
  blockedReason: r.isBlocked ? ["blocked by DEMO-9 (open)", "blocked by DEMO-10 (in_progress)"] : [],
  createdAt: stamp(numberOf(r.code)),
  updatedAt: r.updatedAt,
  project: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
  stats: { lastChange: { at: r.updatedAt, agent: "owner", session: null } },
});

/** The server's order: priority, then most recently updated, then row id. */
const byOrder = (a: Row, b: Row) => a.priority.localeCompare(b.priority) || b.updatedAt.localeCompare(a.updatedAt) || numberOf(b.code) - numberOf(a.code);

/** Keyed by the row it follows, as the server's keyset cursor is. */
const columnPage = (v: Record<string, unknown>) => {
  const statuses = (v.filter as { statuses: string[] | null }).statuses;
  const rows = model.filter((r) => !hidden.has(r.id) && (!statuses || statuses.includes(r.status.toUpperCase()))).sort(byOrder);
  const anchor = typeof v.after === "string" ? model.find((r) => r.id === String(v.after).slice(1)) : undefined;
  const rest = anchor ? rows.filter((r) => byOrder(r, anchor) > 0) : rows;
  const page = rest.slice(0, Number(v.first));
  const connection = {
    pageInfo: { hasNextPage: rest.length > page.length, endCursor: page.length ? `c${page[page.length - 1]!.id}` : null, hasPreviousPage: false, startCursor: null },
    edges: page.map((r) => ({ cursor: `c${r.id}`, node: node(r) })),
  };
  // The answer carries both the field name and its alias.
  return { data: { tasks: connection, column: connection } };
};

const byColumn = (): Partial<Record<DisplayStatus, number>> => {
  const out: Partial<Record<DisplayStatus, number>> = {};
  for (const r of model) if (!hidden.has(r.id)) out[boardColumnOf(r)] = (out[boardColumnOf(r)] ?? 0) + 1;
  return out;
};
const countList = () => statusOrder.map((s) => ({ status: s.toUpperCase(), count: (countsOf?.() ?? byColumn())[s] ?? 0 }));

const counts = (by: Partial<Record<DisplayStatus, number>>): LiveCounts => {
  const col = Object.fromEntries(statusOrder.map((s) => [s, by[s] ?? 0])) as Record<DisplayStatus, number>;
  return { total: 0, byStatus: col, byBoardColumn: col, views: {} as never, waiting: 0 };
};

const boardHandlers = (): HubHandlers => ({
  TaskBoardColumnQuery: columnPage,
  TaskBoardCountsQuery: () => ({ data: { taskCounts: { byBoardColumn: countList() } } }),
  TaskBoardFreshQuery: (v) => ({ data: { nodes: (v.ids as string[]).map((id) => node(onServer(id))) } }),
  useStatusChangeSetMutation: (v) => {
    const r = onServer(String(v.id));
    if (conflict) return { errors: [{ message: "stale", extensions: { code: "CONFLICT" } }] };
    setOnServer(r, String(v.status).toLowerCase() as DisplayStatus);
    return { data: { setTaskStatus: { id: r.id, status: r.status.toUpperCase(), storedStatus: r.stored.toUpperCase(), isBlocked: r.isBlocked, revision: r.revision, updatedAt: r.updatedAt, deferUntil: v.deferUntil ?? null } } };
  },
  useStatusChangeTaskQuery: (v) => {
    const r = onServer(String(v.id));
    return {
      data: {
        node: {
          __typename: "Task",
          id: r.id,
          status: r.status.toUpperCase(),
          storedStatus: r.stored.toUpperCase(),
          isBlocked: r.isBlocked,
          revision: r.revision,
          stats: { lastChange: { at: "2026-10-10T09:00:00Z", agent: "claude", session: "s-7" } },
        },
      },
    };
  },
});

function feed() {
  const batch = new Set<(b: LiveBatch) => void>();
  const refetch = new Set<() => void>();
  return {
    live: {
      on: (fn: (b: LiveBatch) => void) => (batch.add(fn), () => void batch.delete(fn)),
      onRefetch: (fn: () => void) => (refetch.add(fn), () => void refetch.delete(fn)),
    },
    emit: (b: Partial<LiveBatch>) => act(() => batch.forEach((fn) => fn({ changed: [], pulse: {}, counts: counts(byColumn()), replay: false, at: Date.now(), ...b }))),
  };
}

const setUrl = vi.fn();
let f: ReturnType<typeof feed>;

function props(over: Partial<TasksPaneProps> = {}): TasksPaneProps {
  const url: TasksUrl = parseTasksUrl("view=board");
  return { url, filter: url.filter, setUrl, scopeName: "All projects", active: true, live: f.live, counts: null, ...over };
}

function Screen(p: TasksPaneProps) {
  return (
    <>
      <TaskBoard {...p} />
      <StartBlockedDialog />
      <DeferDialog />
    </>
  );
}

const mount = () => render(<Screen {...props()} />, { wrapper: hub.wrapper });

const projectsAnswer = { data: { projects: { edges: [{ node: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true } }], pageInfo: { hasNextPage: false } } } };
const treeAnswer = { data: { viewCounts: [], waitingForMe: { totalCount: 0 } } };
const taskEvent = (seq: number) => ({ seq, truncated: false, entity: "task", entityId: 1, op: "update", at: "2026-10-10T10:00:00Z", agent: null, session: null });

let liveRows: Row[];
const liveAnswer = () => ({
  data: {
    changedTasks: { untilSeq: 9, truncated: false, tasks: liveRows.map((r) => ({ matches: !hidden.has(r.id), task: node(r) })) },
    taskCounts: { total: model.length, byStatus: [], byBoardColumn: countList() },
    viewCounts: [],
    waitingForMe: { totalCount: 0 },
  },
});

function screenHub(extra: HubHandlers = {}) {
  hub = fakeHub({ ...boardHandlers(), ProjectSwitcherQuery: () => projectsAnswer, TaskTreeCountsQuery: () => treeAnswer, LiveTasksQuery: liveAnswer, ...extra });
}
function renderScreen(loc = "/tasks?view=board") {
  navigate(loc, true);
  return render(
    <TasksScreen place={placeOf(loc)}>
      {(s) => (
        <div>
          {s.left}
          {s.main}
          {s.right}
        </div>
      )}
    </TasksScreen>,
    { wrapper: hub.wrapper },
  );
}
let seq = 0;
const emitChange = () => act(() => changeBus.emit(taskEvent(++seq)));
const liveAnswered = (n: number) => waitFor(() => expect(hub.named("LiveTasksQuery").length).toBeGreaterThanOrEqual(n), { timeout: 3000 });

/** Records every DOM state of the open columns: a head's count must match its cards. */
function watchBoard() {
  const bad: string[] = [];
  const check = () => {
    for (const c of ["open", "in_progress", "blocked"] as const) {
      const el = document.querySelector<HTMLElement>(`[data-column="${c}"]`);
      if (!el) continue;
      const cards = el.querySelectorAll("[data-card]:not([data-moved])").length;
      const head = el.querySelector(".ah-bcol__count")?.textContent;
      if (String(cards) !== head) bad.push(`${c}: head ${head}, cards ${cards}`);
    }
  };
  const mo = new MutationObserver(check);
  mo.observe(document.body, { subtree: true, childList: true, characterData: true });
  return { bad, stop: () => mo.disconnect() };
}

const col = (c: DisplayStatus) => document.querySelector<HTMLElement>(`[data-column="${c}"]`)!;
// A card also has an Open button.
const title = (code: string) =>
  within(document.querySelector<HTMLElement>(`[data-card]:not([data-moved]) .ah-bcard__title[title="Task ${code.slice("DEMO-".length)}"]`)?.closest("article") ?? document.body).getByRole("button", {
    name: `Task ${code.slice("DEMO-".length)}`,
  });
const cardIn = (c: DisplayStatus, code: string) => within(col(c)).queryByRole("button", { name: `Task ${code.slice("DEMO-".length)}` });
const realCard = (c: DisplayStatus, id: string) => col(c).querySelector<HTMLElement>(`[data-card="${id}"]:not([data-moved])`);
const placeholderIn = (c: DisplayStatus, id: string) => col(c).querySelector<HTMLElement>(`[data-card="${id}"][data-moved="true"]`);
const countIn = (c: DisplayStatus) => col(c).querySelector(".ah-bcol__count")!.textContent;
const key = (code: string, k: string, mods: { ctrlKey?: boolean; shiftKey?: boolean } = {}) => fireEvent.keyDown(title(code), { key: k, ...mods });
const right = (code: string) => key(code, "ArrowRight", { ctrlKey: true, shiftKey: true });
const at = (x: number) => ({ clientX: x, clientY: 10, pointerId: 1 });
const drag = (code: string, to: DisplayStatus, release = true) => {
  fireEvent.pointerDown(title(code), { button: 0, clientX: 10, clientY: 10, pointerId: 1 });
  fireEvent.pointerMove(col(to), at(60));
  if (release) fireEvent.pointerUp(col(to), at(60));
};

beforeEach(() => {
  model = [row(1), blocked(2, "open"), blocked(3, "in_progress"), row(4, { status: "in_progress", stored: "in_progress", priority: "P0" })];
  hidden = new Set();
  liveRows = [];
  countsOf = null;
  conflict = false;
  f = feed();
  setUrl.mockReset();
  projectList.set(null);
  waitingNow.set(null);
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
  hub = fakeHub(boardHandlers());
});
afterEach(() => {
  navigate("/", true);
  for (const x of tabs.get().open) closeTab(x.id);
});

describe("TaskBoard: an id text asks every column", () => {
  it("the done column is asked for DEMO-n under an open-only filter, never for words", () => {
    const base = { ...parseTasksUrl("").filter, statuses: ["open" as DisplayStatus] };
    expect(askFor({ ...base, text: "dm-1328" }, "done")).toEqual(["done"]);
    expect(askFor({ ...base, text: "1328" }, "in_progress")).toEqual(["in_progress", "blocked"]);
    expect(askFor({ ...base, text: "probe" }, "done")).toBeNull();
  });
});

describe("TaskBoard: open, select, sign-in", () => {
  it("selecting a card replaces the history entry, as the list does", async () => {
    mount();
    await waitFor(() => expect(cardIn("open", "DEMO-1")).not.toBeNull());
    fireEvent.click(title("DEMO-1"));
    await waitFor(() => expect(setUrl).toHaveBeenCalled());
    expect(setUrl.mock.calls.at(-1)![0]).toMatchObject({ selected: "DEMO-1" });
    expect(setUrl.mock.calls.at(-1)![1]).toBe(true);
  });

  it("a sign-in after a failed read reads the board again", async () => {
    let fail = true;
    const h = boardHandlers();
    hub = fakeHub({ ...h, TaskBoardColumnQuery: (v) => (fail ? new Response("", { status: 401 }) : h.TaskBoardColumnQuery!(v)) });
    session.set("signedIn");
    mount();
    await screen.findByText(/HTTP 401/);
    act(() => session.set("expired"));
    fail = false;
    act(() => newSession("signedIn"));
    await waitFor(() => expect(cardIn("open", "DEMO-1")).not.toBeNull());
    session.set("unknown");
  });
});

describe("TaskBoard", () => {
  it("column counts = taskCounts byBoardColumn", async () => {
    countsOf = () => ({ open: 7, in_progress: 2, blocked: 1, done: 31 });
    mount();
    await waitFor(() => expect(countIn("open")).toBe("7"));
    expect(countIn("in_progress")).toBe("2");
    expect(countIn("blocked")).toBe("1");
    // Done is out of the default filter: never read, its head is a dash.
    expect(countIn("done")).toBe("\u2013");
    expect(col("done").querySelector(".ah-bcol__count")!.getAttribute("title")).toBe("The filter hides these tasks");
    expect(hub.named("TaskBoardColumnQuery").some((c) => JSON.stringify(c.variables).includes("DONE"))).toBe(false);
    expect(within(col("open")).getByRole("button", { name: /Show more \(6 left\)/ })).toBeTruthy();
  });

  it("a column count is byBoardColumn exactly: never raised to the cards shown", async () => {
    // The counts came before the card was written: 0 in open while one card is on view.
    countsOf = () => ({ open: 0, in_progress: 2, blocked: 1 });
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    expect(countIn("open")).toBe("0");
    expect(col("open").getAttribute("aria-label")).toContain("0");
  });

  it("the live counts replace the board's own", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    expect(countIn("open")).toBe("1");
    const view = render(<Screen {...props({ counts: counts({ open: 12 }) })} />, { wrapper: hub.wrapper });
    await waitFor(() => expect(view.container.querySelector('[data-column="open"] .ah-bcol__count')!.textContent).toBe("12"));
  });

  it("in progress holds the started blocked task with its lock line, blocked only the open one", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 3" });
    expect(cardIn("in_progress", "DEMO-3")).toBeTruthy();
    expect(cardIn("blocked", "DEMO-3")).toBeNull();
    expect(cardIn("blocked", "DEMO-2")).toBeTruthy();
    expect(within(col("in_progress")).getByText("DEMO-9, DEMO-10")).toBeTruthy();
    const asked = hub.named("TaskBoardColumnQuery").map((c) => c.variables.filter as { statuses: string[] });
    expect(asked.some((x) => x.statuses.join() === "IN_PROGRESS,BLOCKED")).toBe(true);
    expect(
      within(col("in_progress"))
        .getAllByRole("button", { name: /^Task \d$/ })
        .map((b) => b.textContent),
    ).toEqual(["Task 4", "Task 3"]);
  });

  it("Show more reads the next page of that column into it", async () => {
    model = [row(1, { priority: "P0" }), ...Array.from({ length: 59 }, (_, i) => row(10 + i, { updatedAt: stamp(i) }))];
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    expect(within(col("open")).getAllByRole("button", { name: /^Task \d+$/ })).toHaveLength(50);
    await userEvent.click(within(col("open")).getByRole("button", { name: /Show more \(10 left\)/ }));
    await waitFor(() => expect(within(col("open")).getAllByRole("button", { name: /^Task \d+$/ })).toHaveLength(60));
    expect(within(col("open")).queryByRole("button", { name: /Show more/ })).toBeNull();
    const asked = hub.named("TaskBoardColumnQuery").filter((c) => (c.variables.filter as { statuses: string[] }).statuses.join() === "OPEN");
    expect(asked[0]!.variables.after).toBeNull();
    expect(asked[1]!.variables.after).toMatch(/^cT\d+$/);
  });

  it("a drop on blocked is refused with the words", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    drag("DEMO-1", "blocked", false);
    expect(screen.getByText("Blocked comes from links: add a blocks link instead")).toBeTruthy();
    fireEvent.pointerUp(col("blocked"), at(60));
    await actAsync(() => undefined);
    expect(hub.named("useStatusChangeSetMutation")).toHaveLength(0);
    expect(cardIn("open", "DEMO-1")).toBeTruthy();
    right("DEMO-4");
    expect(await screen.findByText("Blocked comes from links: add a blocks link instead")).toBeTruthy();
    expect(hub.named("useStatusChangeSetMutation")).toHaveLength(0);
  });

  it("a blocked open task cannot go back to open or be done, with the words", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 3" });
    key("DEMO-3", "ArrowLeft", { ctrlKey: true, shiftKey: true });
    expect(await screen.findByText("A blocked task cannot go back to open")).toBeTruthy();
    expect(hub.named("useStatusChangeSetMutation")).toHaveLength(0);
  });

  it("Ctrl+Shift+Right moves the status: the card goes from the hub's answer, no column is read again and no placeholder is left", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    const reads = hub.named("TaskBoardColumnQuery").length;
    right("DEMO-1");
    await waitFor(() => expect(hub.named("useStatusChangeSetMutation")).toHaveLength(1));
    expect(hub.named("useStatusChangeSetMutation")[0]!.variables).toEqual({ id: "T1", revision: 1, status: "IN_PROGRESS", deferUntil: null });
    await waitFor(() => expect(cardIn("in_progress", "DEMO-1")).toBeTruthy());
    expect(cardIn("open", "DEMO-1")).toBeNull();
    await waitFor(() => expect(document.activeElement).toBe(cardIn("in_progress", "DEMO-1")));
    expect(document.querySelector("[data-moved]")).toBeNull();
    expect(hub.named("TaskBoardColumnQuery")).toHaveLength(reads);
    // The board reads its own counts again until a live answer brings them.
    await waitFor(() => expect(countIn("in_progress")).toBe("3"));
    expect(countIn("open")).toBe("0");
    expect(screen.queryByRole("button", { name: /Show more/ })).toBeNull();
    expect(
      within(col("in_progress"))
        .getAllByRole("button", { name: /^Task \d$/ })
        .map((b) => b.textContent),
    ).toEqual(["Task 4", "Task 3", "Task 1"]);
  });

  it("starting a blocked task asks, then the card sits in in progress with its lock line", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 2" });
    key("DEMO-2", "ArrowLeft", { ctrlKey: true, shiftKey: true });
    expect(await screen.findByText("DEMO-2 is still blocked. Start it anyway?")).toBeTruthy();
    expect(hub.named("useStatusChangeSetMutation")).toHaveLength(0);
    await userEvent.click(screen.getByRole("button", { name: /Start anyway/ }));
    await waitFor(() => expect(cardIn("in_progress", "DEMO-2")).toBeTruthy());
    expect(cardIn("blocked", "DEMO-2")).toBeNull();
    expect(hub.named("useStatusChangeSetMutation")[0]!.variables).toEqual({ id: "T2", revision: 1, status: "IN_PROGRESS", deferUntil: null });
    expect(within(col("in_progress")).getAllByText("DEMO-9, DEMO-10")).toHaveLength(2);
  });

  it("deferred asks for a date", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    drag("DEMO-1", "deferred");
    fireEvent.change(await screen.findByLabelText("Date (DD.MM.YYYY)"), { target: { value: "12.10.2099" } });
    expect(hub.named("useStatusChangeSetMutation")).toHaveLength(0);
    await userEvent.click(screen.getByRole("button", { name: /^Defer/ }));
    await waitFor(() => expect(cardIn("deferred", "DEMO-1")).toBeTruthy());
    expect(hub.named("useStatusChangeSetMutation")[0]!.variables).toMatchObject({ id: "T1", revision: 1, status: "DEFERRED" });
    expect(hub.named("useStatusChangeSetMutation")[0]!.variables.deferUntil).toBe(new Date(2099, 9, 12).toISOString());
  });

  it("a conflict: the card is read again and the note sits under it; the next successful move takes the note away", async () => {
    conflict = true;
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    setOnServer(onServer("T1"), "deferred");
    right("DEMO-1");
    const note = await screen.findByText("DEMO-1: Changed meanwhile - drag again");
    const card = realCard("deferred", "T1")!;
    expect(card).not.toBeNull();
    expect(card.nextElementSibling!.contains(note)).toBe(true);
    expect(placeholderIn("open", "T1")).not.toBeNull();
    await waitFor(() => expect(countIn("open")).toBe("0"));
    expect(countIn("deferred")).toBe("1");
    expect(screen.queryByRole("button", { name: /Show more/ })).toBeNull();
    conflict = false;
    right("DEMO-1");
    await waitFor(() => expect(cardIn("watch", "DEMO-1")).toBeTruthy());
    expect(screen.queryByText("DEMO-1: Changed meanwhile - drag again")).toBeNull();
    await waitFor(() => expect(countIn("watch")).toBe("1"));
    expect(countIn("deferred")).toBe("0");
  });

  it("a replayed batch draws the edge only, never the fill, and a stale one nothing", async () => {
    mount();
    await screen.findByRole("button", { name: "Task 1" });
    f.emit({ replay: true, pulse: { T4: "trace" }, changed: [] });
    await waitFor(() => expect(col("in_progress").querySelector('[data-card="T4"]')!.className).toContain("ah-bcard--trace"));
    expect(col("in_progress").querySelector('[data-card="T4"]')!.className).not.toContain("ah-bcard--pulse");
    f.emit({ replay: true, pulse: {}, changed: [] });
    await actAsync(() => undefined);
    expect(col("open").querySelector('[data-card="T1"]')!.className).not.toMatch(/ah-bcard--(pulse|trace|peak)/);
    expect(document.querySelector("[data-moved]")).toBeNull();
  });
});

describe("TaskBoard on the screen's one live request", () => {
  it("a live answer moves the card and sets the counts in one render, and reads no column again", async () => {
    // A real network answers later than one microtask: 40 ms on a fake clock.
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout"] });
    try {
      screenHub({
        TaskBoardColumnQuery: async (v) => {
          const answer = columnPage(v);
          let answer40 = () => {};
          const answered = new Promise<void>((resolve) => {
            answer40 = resolve;
          });
          setTimeout(answer40, 40);
          await answered;
          return answer;
        },
      });
      renderScreen();
      await act(() => vi.advanceTimersByTimeAsync(40));
    } finally {
      vi.useRealTimers();
    }
    await screen.findByRole("button", { name: "Task 1" });
    await waitFor(() => expect(countIn("open")).toBe("1"));
    const reads = hub.named("TaskBoardColumnQuery").length;
    const w = watchBoard();
    setOnServer(onServer("T1"), "in_progress");
    liveRows = [onServer("T1")];
    emitChange();
    await waitFor(() => expect(realCard("in_progress", "T1")).not.toBeNull(), { timeout: 3000 });
    await actAsync(() => undefined);
    w.stop();
    expect(w.bad).toEqual([]);
    expect(countIn("in_progress")).toBe("3");
    expect(countIn("open")).toBe("0");
    expect(hub.named("TaskBoardColumnQuery")).toHaveLength(reads);
    expect(realCard("in_progress", "T1")!.className).toContain("ah-bcard--pulse");
    expect(placeholderIn("open", "T1")!.textContent).toContain("in progress");
    expect(col("in_progress").querySelector('[data-card="T1"][data-moved]')).toBeNull();
    expect(col("open").querySelector("[data-moved] button")!.getAttribute("tabindex")).toBe("-1");
    expect(realCard("in_progress", "T4")!.className).not.toContain("ah-bcard--pulse");
  });

  it("a new task that matches comes in at its place by priority and updated, a card that went to another column leaves its old one", async () => {
    screenHub();
    renderScreen();
    await screen.findByRole("button", { name: "Task 4" });
    const five = row(5, { status: "in_progress", stored: "in_progress", priority: "P1", updatedAt: "2026-10-10T13:00:00.000Z" });
    model.push(five);
    liveRows = [five];
    emitChange();
    await waitFor(() => expect(realCard("in_progress", "T5")).not.toBeNull(), { timeout: 3000 });
    expect(
      within(col("in_progress"))
        .getAllByRole("button", { name: /^Task \d$/ })
        .map((b) => b.textContent),
    ).toEqual(["Task 4", "Task 5", "Task 3"]);
    expect(countIn("in_progress")).toBe("3");
    expect(document.querySelector("[data-moved]")).toBeNull();
  });

  it("a collapsed column is read fresh when it is opened again, so a card is in one column only", async () => {
    model.push(row(9, { status: "done", stored: "done" }));
    screenHub();
    renderScreen("/tasks?view=board&status=all");
    await screen.findByRole("button", { name: "Task 1" });
    const toggle = (c: DisplayStatus) => col(c).querySelector<HTMLButtonElement>(".ah-bcol__toggle")!;
    await userEvent.click(toggle("done"));
    await waitFor(() => expect(realCard("done", "T9")).not.toBeNull());
    await userEvent.click(toggle("done"));
    expect(col("done").querySelector(".ah-bcol__body")).toBeNull();
    setOnServer(onServer("T9"), "open");
    liveRows = [onServer("T9")];
    emitChange();
    await waitFor(() => expect(realCard("open", "T9")).not.toBeNull(), { timeout: 3000 });
    await userEvent.click(toggle("done"));
    await waitFor(() => expect(col("done").querySelector(".ah-bcol__body")).not.toBeNull());
    await actAsync(() => undefined);
    expect(realCard("done", "T9")).toBeNull();
    expect(document.querySelectorAll('[data-card="T9"]:not([data-moved])')).toHaveLength(1);
    expect(countIn("done")).toBe("0");
  });

  it("the owner's own move leaves no placeholder even when the live answer comes before the hub's answer to the move", async () => {
    const gate = deferred<void>();
    screenHub({
      useStatusChangeSetMutation: async (v) => {
        await gate.promise;
        const r = onServer(String(v.id));
        return { data: { setTaskStatus: { id: r.id, status: r.status.toUpperCase(), storedStatus: r.stored.toUpperCase(), isBlocked: r.isBlocked, revision: r.revision, updatedAt: r.updatedAt, deferUntil: null } } };
      },
    });
    renderScreen();
    await screen.findByRole("button", { name: "Task 1" });
    right("DEMO-1");
    await waitFor(() => expect(hub.named("useStatusChangeSetMutation")).toHaveLength(1));
    setOnServer(onServer("T1"), "in_progress");
    liveRows = [onServer("T1")];
    emitChange();
    await liveAnswered(1);
    await waitFor(() => expect(realCard("in_progress", "T1")).not.toBeNull(), { timeout: 3000 });
    gate.resolve();
    await pastWindow(50);
    expect(document.querySelector("[data-moved]")).toBeNull();
    expect(document.querySelectorAll('[data-card="T1"]')).toHaveLength(1);
  });

  it("a live batch that arrives during the first read is applied after it", async () => {
    const gate = deferred<void>();
    screenHub({
      TaskBoardColumnQuery: (v) => {
        const answer = columnPage(v);
        return gate.promise.then(() => answer);
      },
    });
    renderScreen();
    await waitFor(() => expect(hub.named("TaskBoardColumnQuery").length).toBeGreaterThan(0));
    setOnServer(onServer("T1"), "in_progress");
    liveRows = [onServer("T1")];
    emitChange();
    await liveAnswered(1);
    await actAsync(() => undefined);
    gate.resolve();
    await waitFor(() => expect(realCard("in_progress", "T1")).not.toBeNull(), { timeout: 3000 });
    expect(realCard("open", "T1")).toBeNull();
    expect(placeholderIn("open", "T1")).not.toBeNull();
    expect(countIn("in_progress")).toBe("3");
  });

  it("the conflict note stays while the card is delivered again at the same revision and goes when a newer one is read", async () => {
    conflict = true;
    screenHub();
    renderScreen();
    await screen.findByRole("button", { name: "Task 1" });
    setOnServer(onServer("T1"), "deferred");
    right("DEMO-1");
    await screen.findByText("DEMO-1: Changed meanwhile - drag again");
    expect(screen.getAllByText("DEMO-1: Changed meanwhile - drag again")).toHaveLength(1);
    // The live answer for the agent's own write brings the revision the card was read at: the note stays.
    liveRows = [onServer("T1")];
    emitChange();
    await liveAnswered(1);
    await pastWindow(50);
    expect(screen.getAllByText("DEMO-1: Changed meanwhile - drag again")).toHaveLength(1);
    setOnServer(onServer("T1"), "deferred");
    liveRows = [onServer("T1")];
    emitChange();
    await liveAnswered(2);
    await waitFor(() => expect(screen.queryByText("DEMO-1: Changed meanwhile - drag again")).toBeNull());
    expect(realCard("deferred", "T1")).not.toBeNull();
  });

  it("the store collecting what nothing retains leaves the board's rows alone", async () => {
    screenHub();
    renderScreen();
    await screen.findByRole("button", { name: "Task 4" });
    act(() => (hub.env.getStore() as unknown as { __gc: () => void }).__gc());
    setOnServer(onServer("T1"), "in_progress");
    liveRows = [onServer("T1")];
    emitChange();
    await waitFor(() => expect(realCard("in_progress", "T1")).not.toBeNull(), { timeout: 3000 });
    expect(
      within(col("in_progress"))
        .getAllByRole("button", { name: /^Task \d$/ })
        .map((b) => b.textContent),
    ).toEqual(["Task 4", "Task 3", "Task 1"]);
    expect(within(col("blocked")).getByText("DEMO-9, DEMO-10")).toBeTruthy();
  });

  it("a card that stops matching the filter stays in its column, uncounted, with its note", async () => {
    screenHub();
    renderScreen();
    await screen.findByRole("button", { name: "Task 1" });
    hidden.add("T1");
    onServer("T1").revision++;
    liveRows = [onServer("T1")];
    emitChange();
    await waitFor(() => expect(countIn("open")).toBe("0"), { timeout: 3000 });
    const card = realCard("open", "T1")!;
    expect(card).not.toBeNull();
    expect(card.nextElementSibling!.textContent).toContain("No longer matches the filter");
    expect(placeholderIn("open", "T1")).toBeNull();
  });
});

describe("TaskBoard numbers and pager: the hub's counts, never the cards that happen to be loaded", () => {
  const fifty = (status: DisplayStatus = "open") => Array.from({ length: 51 }, (_, i) => row(i + 1, { status, stored: status }));
  const showMore = (c: DisplayStatus, n: number) => within(col(c)).getByRole("button", { name: `Show more (${n} left)` });
  const cardsOn = (c: DisplayStatus) => col(c).querySelectorAll("[data-card]:not([data-moved])").length;

  it("a loaded card that stopped matching does not hide the row the hub still has: Show more stays, says 1 left and loads it", async () => {
    model = fifty();
    screenHub();
    renderScreen();
    await screen.findByRole("button", { name: "Task 51" });
    expect(countIn("open")).toBe("51");
    expect(showMore("open", 1)).toBeTruthy();
    hidden.add("T30");
    onServer("T30").revision++;
    liveRows = [onServer("T30")];
    emitChange();
    await waitFor(() => expect(countIn("open")).toBe("50"), { timeout: 3000 });
    expect(realCard("open", "T30")!.nextElementSibling!.textContent).toContain("No longer matches the filter");
    await userEvent.click(showMore("open", 1));
    await waitFor(() => expect(realCard("open", "T1")).not.toBeNull());
    expect(within(col("open")).queryByRole("button", { name: /Show more/ })).toBeNull();
    expect(countIn("open")).toBe("50");
  });

  it("a card that a live answer moves out of a partly loaded column leaves head and pager at the hub's numbers; its placeholder is no card", async () => {
    model = fifty();
    screenHub();
    renderScreen();
    await screen.findByRole("button", { name: "Task 51" });
    setOnServer(onServer("T30"), "in_progress");
    liveRows = [onServer("T30")];
    emitChange();
    await waitFor(() => expect(realCard("in_progress", "T30")).not.toBeNull(), { timeout: 3000 });
    expect(countIn("open")).toBe("50");
    expect(countIn("in_progress")).toBe("1");
    expect(placeholderIn("open", "T30")).not.toBeNull();
    expect(cardsOn("open")).toBe(49);
    expect(within(col("in_progress")).queryByRole("button", { name: /Show more/ })).toBeNull();
    await userEvent.click(showMore("open", 1));
    await waitFor(() => expect(realCard("open", "T1")).not.toBeNull());
    expect(within(col("open")).queryByRole("button", { name: /Show more/ })).toBeNull();
  });

  it("a column opened again is read fresh with the hub's head and pager, not the cards it had", async () => {
    model = fifty("done");
    screenHub();
    renderScreen("/tasks?view=board&status=all");
    await waitFor(() => expect(countIn("done")).toBe("51"));
    const toggle = () => col("done").querySelector<HTMLButtonElement>(".ah-bcol__toggle")!;
    await userEvent.click(toggle());
    await waitFor(() => expect(cardsOn("done")).toBe(50));
    expect(showMore("done", 1)).toBeTruthy();
    await userEvent.click(toggle());
    expect(col("done").querySelector(".ah-bcol__body")).toBeNull();
    expect(countIn("done")).toBe("51");
    await userEvent.click(toggle());
    await waitFor(() => expect(col("done").querySelector(".ah-bcol__body")).not.toBeNull());
    expect(cardsOn("done")).toBe(50);
    expect(showMore("done", 1)).toBeTruthy();
  });

  it("nothing is listed or counted before the hub has answered", async () => {
    const gate = deferred<void>();
    screenHub({
      TaskBoardColumnQuery: (v) => {
        const answer = columnPage(v);
        return gate.promise.then(() => answer);
      },
    });
    renderScreen();
    await waitFor(() => expect(hub.named("TaskBoardColumnQuery").length).toBeGreaterThan(0));
    await pastWindow(30);
    expect(document.querySelector("[data-column]")).toBeNull();
    expect(screen.getByText("Reading the board...")).toBeTruthy();
    gate.resolve();
    await screen.findByRole("button", { name: "Task 1" });
    expect(countIn("open")).toBe("1");
    expect(countIn("in_progress")).toBe("2");
  });
});

/** Flushes every pending answer and timer within `ms` on fake time, for a negative check. */
async function pastWindow(ms: number) {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
}

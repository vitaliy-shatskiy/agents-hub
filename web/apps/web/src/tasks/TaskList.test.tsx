// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { parseTasksUrl, type TasksUrl } from "@agentshub/core/tasks/filter";
import { location$, navigate, placeOf } from "../routes";
import { changeBus } from "../shell/changeBus";
import { readOnlySession, setReadOnly } from "../shell/readOnly";
import { toasts } from "../shell/toasts";
import { projectList } from "../shell/ProjectSwitcher";
import { newSession, reachable, session } from "../state";
import { deferred, fakeHub } from "./fakeHub";
import { DeferDialog } from "./dialogs/DeferDialog";
import { StartBlockedDialog } from "./dialogs/StartBlockedDialog";
import { closeTab, tabs } from "./tabs";
import { columnWidths, placeRows, titleMin, TaskList, type ListVars } from "./TaskList";
import type { LiveBatch } from "./live";
import { commitLocalUpdate, fetchQuery } from "react-relay";
import { ConnectionHandler } from "relay-runtime";
import { toFilterInput } from "@agentshub/core/tasks/filter";
import TaskListQueryNode from "./__generated__/TaskListQuery.graphql";
import TaskListFreshQueryNode from "./__generated__/TaskListFreshQuery.graphql";
import TaskListPaginationQueryNode from "./__generated__/TaskListPaginationQuery.graphql";
import { TasksScreen, type TasksPaneProps } from "./TasksScreen";

const stamp = (n: number) => `2026-10-09T10:${String(n).padStart(2, "0")}:00Z`;
const node = (n: number, o: Record<string, unknown> = {}) => ({
  __typename: "Task",
  id: `T${n}`,
  rowId: n,
  displayId: `DEMO-${n}`,
  type: "task",
  title: `Task ${n}`,
  status: "OPEN",
  storedStatus: "OPEN",
  isBlocked: false,
  blockedReason: [],
  priority: "P2",
  size: null,
  hours: null,
  labels: [],
  deferUntil: null,
  dueAt: null,
  revision: 1,
  work: false,
  createdAt: stamp(n),
  updatedAt: stamp(n),
  waitingForOwner: false,
  project: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
  stats: { lastChange: { at: stamp(n), agent: "owner", session: null } },
  ...o,
});
const page = (nodes: unknown[], total: number, more = false) => ({
  tasks: { edges: nodes.map((n) => ({ node: n, cursor: `c-${(n as { id: string }).id}` })), pageInfo: { endCursor: more ? "end" : null, hasNextPage: more } },
  taskCounts: { total },
});
const listAnswer = (nodes: unknown[], total: number, more = false) => ({ data: { ...page(nodes, total, more), taskLimits: { bulk: 100 } } });
/** The order "updated, newest first". */
const twelve = () => Array.from({ length: 12 }, (_, i) => node(12 - i));

const liveAnswer = (tasks: { matches: boolean; task: unknown }[], total: number) => ({
  data: {
    changedTasks: { untilSeq: 9, truncated: false, tasks },
    taskCounts: { total, byStatus: [], byBoardColumn: [] },
    viewCounts: [],
    waitingForMe: { totalCount: 0 },
  },
});
const truncatedAnswer = { data: { changedTasks: { untilSeq: 9, truncated: true, tasks: [] }, taskCounts: { total: 250, byStatus: [], byBoardColumn: [] }, viewCounts: [], waitingForMe: { totalCount: 0 } } };
const projectsAnswer = {
  data: { projects: { edges: [{ node: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true } }], pageInfo: { hasNextPage: false } } },
};
const treeAnswer = { data: { viewCounts: [], waitingForMe: { totalCount: 0 } } };
const conflict = { errors: [{ message: "stale", extensions: { code: "CONFLICT" } }], data: null };
const taskEvent = (seq: number) => ({ seq, truncated: false, entity: "task", entityId: 1, op: "update", at: "2026-10-09T10:00:00Z", agent: null, session: null });

const rowEl = (id: string) => document.querySelector<HTMLElement>(`[data-row="${id}"]`);
const rowIds = () => [...document.querySelectorAll<HTMLElement>("tbody tr[data-row]")].map((r) => r.dataset.row);

/** Records every footer text, intermediate renders included. Only the footer's own text counts: other islands may
 * commit in separate batches. */
function watchFooter() {
  const seen: string[] = [];
  const footer = "tfoot [data-footer-count]";
  const text = () => document.querySelector(footer)?.textContent ?? null;
  const mo = new MutationObserver((records) => {
    for (const r of records) if (r.oldValue !== null && r.target.parentElement?.matches(footer) && seen.at(-1) !== r.oldValue) seen.push(r.oldValue);
    const now = text();
    if (now !== null && seen.at(-1) !== now) seen.push(now);
  });
  mo.observe(document.body, { subtree: true, childList: true, characterData: true, characterDataOldValue: true });
  return { seen, stop: () => mo.disconnect() };
}

let hub: ReturnType<typeof fakeHub>;

function renderScreen(loc = "/tasks") {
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

function screenHub(extra: Parameters<typeof fakeHub>[0] = {}) {
  hub = fakeHub({
    ProjectSwitcherQuery: () => projectsAnswer,
    TaskTreeCountsQuery: () => treeAnswer,
    TaskListQuery: () => listAnswer(twelve(), 12),
    LiveTasksQuery: () => liveAnswer([], 12),
    ...extra,
  });
}

const emitChange = (seq = 1) => act(() => changeBus.emit(taskEvent(seq)));

let liveHub: ReturnType<typeof fakeLive>;
function fakeLive() {
  const fns = new Set<(b: LiveBatch) => void>();
  return {
    feed: { on: (fn: (b: LiveBatch) => void) => (fns.add(fn), () => void fns.delete(fn)), onRefetch: () => () => undefined } as TasksPaneProps["live"],
    emit: (b: LiveBatch) => act(() => fns.forEach((fn) => fn(b))),
  };
}

function ListHost({ start = "" }: { start?: string }) {
  const [url, setUrl] = useState<TasksUrl>(() => parseTasksUrl(start));
  const live = useState(() => (liveHub = fakeLive()))[0];
  return (
    <>
      <TaskList url={url} filter={url.filter} setUrl={(u) => setUrl(u)} scopeName="All projects" active live={live.feed} counts={null} />
      <StartBlockedDialog />
      <DeferDialog />
    </>
  );
}

function renderList(extra: Parameters<typeof fakeHub>[0] = {}, start = "") {
  hub = fakeHub({ ProjectSwitcherQuery: () => projectsAnswer, TaskListQuery: () => listAnswer(twelve(), 12), ...extra });
  return render(<ListHost start={start} />, { wrapper: hub.wrapper });
}

/** A menu row acts on the second click: the first one selects it. */
async function pick(role: string, name: string | RegExp) {
  const item = await screen.findByRole(role, { name });
  await userEvent.click(item);
  // A picker acts and closes on one click; an action menu on the selected row's second click.
  if (role === "menuitemradio") return void expect(document.contains(item)).toBe(false);
  expect(document.contains(item)).toBe(true);
  await userEvent.click(item);
}

function stubWidth(w: number) {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      constructor(private cb: ResizeObserverCallback) {}
      observe() {
        setTimeout(() => this.cb([{ contentRect: { width: w } } as ResizeObserverEntry], this as unknown as ResizeObserver), 0);
      }
      disconnect() {}
      unobserve() {}
    },
  );
}

beforeEach(() => {
  projectList.set(null);
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});
afterEach(() => {
  vi.unstubAllGlobals();
  navigate("/", true);
  for (const x of tabs.get().open) closeTab(x.id);
});

describe("TaskList footer", () => {
  it("footer = rows = total after a live change: a row that stops matching stays dimmed and 12 of 12 becomes 11 of 11", async () => {
    // Another island's commit is no footer reading.
    const tree = deferred<unknown>();
    screenHub({ TaskTreeCountsQuery: () => tree.promise, LiveTasksQuery: () => liveAnswer([{ matches: false, task: node(5, { status: "DONE", storedStatus: "DONE", revision: 2 }) }], 11) });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    const footers = watchFooter();
    tree.resolve(treeAnswer);
    await waitFor(() => expect(document.querySelector(".ah-tree__meta")).not.toBeNull());
    emitChange();
    await screen.findByText("11 of 11 · All projects", {}, { timeout: 3000 });
    footers.stop();
    expect(rowIds()).toHaveLength(12);
    expect(rowEl("T5")!.className).toContain("ah-row--out");
    expect(rowEl("T5")!.textContent).toContain("done");
    expect(rowEl("T4")!.className).not.toContain("ah-row--out");
    expect(footers.seen.filter((s) => /^\d+ of \d+/.test(s))).toEqual(["12 of 12 · All projects", "11 of 11 · All projects"]);
  });

  it("rows that left are not counted as shown: 12 of 112 becomes 11 of 111, not 12 of 111", async () => {
    screenHub({
      TaskListQuery: () => listAnswer(twelve(), 112, true),
      LiveTasksQuery: () => liveAnswer([{ matches: false, task: node(5, { status: "DONE", storedStatus: "DONE", revision: 2 }) }], 111),
    });
    renderScreen();
    await screen.findByText("12 of 112 · All projects · more rows load on scroll");
    emitChange();
    await screen.findByText("11 of 111 · All projects · more rows load on scroll", {}, { timeout: 3000 });
    expect(rowIds()).toHaveLength(12);
  });

  it("a live insert into 12 of 12 never renders 13 of 12, even when the answer's total lags behind its rows", async () => {
    screenHub({ LiveTasksQuery: () => liveAnswer([{ matches: true, task: node(13) }], 12) });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    const footers = watchFooter();
    emitChange();
    await waitFor(() => expect(rowIds()).toHaveLength(13), { timeout: 3000 });
    footers.stop();
    for (const s of footers.seen) {
      const m = /^(\d+) of (\d+)/.exec(s);
      if (m) expect(Number(m[1])).toBeLessThanOrEqual(Number(m[2]));
    }
    expect(screen.getByText("12 of 12 · All projects")).toBeTruthy();
  });

  it("a live insert with its own count reads 13 of 13 in the render that shows the row", async () => {
    screenHub({ LiveTasksQuery: () => liveAnswer([{ matches: true, task: node(13) }], 13) });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    const footers = watchFooter();
    emitChange();
    await screen.findByText("13 of 13 · All projects", {}, { timeout: 3000 });
    footers.stop();
    expect(rowIds()).toHaveLength(13);
    expect(footers.seen.filter((s) => /^\d+ of \d+/.test(s))).toEqual(["12 of 12 · All projects", "13 of 13 · All projects"]);
  });

  it("more rows load on scroll shows only while rows remain", async () => {
    renderList({ TaskListQuery: () => listAnswer(twelve(), 112, true) });
    expect(await screen.findByText("12 of 112 · All projects · more rows load on scroll")).toBeTruthy();
  });
});

describe("TaskList columns", () => {
  it("columns leave in the specified order at 1920 (container 1180 px): hours, org, due gone, title >= 280", async () => {
    stubWidth(1180);
    renderList();
    await screen.findByRole("grid");
    await waitFor(() => expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).not.toContain("Hours"));
    const headers = screen.getAllByRole("columnheader").map((h) => h.textContent);
    expect(headers.slice(0, 4)).toEqual(["ID", "Type", "Title", "Status"]);
    for (const gone of ["Hours", "Org", "Due / defer"]) expect(headers).not.toContain(gone);
    for (const kept of ["Changed by", "Updated", "Labels", "Size", "Type", "Project", "Priority"]) expect(headers.some((h) => h?.startsWith(kept))).toBe(true);
    const w = columnWidths;
    const fixed = w.id + w.status + w.priority + w.size + w.labels + w.type + w.project + w.updated + w.changedBy + 32;
    expect(1180 - fixed).toBeGreaterThanOrEqual(titleMin);
  });

  it("a single project has no Project and Org columns", async () => {
    stubWidth(3000);
    renderList({}, "project=DEMO");
    await screen.findByRole("grid");
    await screen.findByText("Task 12");
    const headers = screen.getAllByRole("columnheader").map((h) => h.textContent);
    expect(headers).not.toContain("Project");
    expect(headers).not.toContain("Org");
    expect(headers).toContain("Hours");
  });

  it("by-agent labels carry the terminal glyph; changed by shows the glyph and the agent", async () => {
    stubWidth(3000);
    renderList({ TaskListQuery: () => listAnswer([node(3, { labels: ["by-agent", "ux"], stats: { lastChange: { at: stamp(3), agent: "claude", session: "s-1" } } })], 1) });
    await screen.findByRole("grid");
    const row = rowEl("T3")!;
    expect(within(row).getByLabelText("Created by an agent")).toBeTruthy();
    expect(row.textContent).toContain("claude");
    expect(row.textContent).toContain("09.10.2026");
  });

  it("changed by keeps the glyph and the name on one line, the name truncating", async () => {
    stubWidth(3000);
    renderList({ TaskListQuery: () => listAnswer([node(3, { stats: { lastChange: { at: stamp(3), agent: "claude", session: "s-1" } } })], 1) });
    await screen.findByRole("grid");
    const at = screen.getAllByRole("columnheader").findIndex((h) => h.textContent === "Changed by");
    const cell = rowEl("T3")!.querySelectorAll("td")[at]!;
    expect(cell.children).toHaveLength(1);
    const line = cell.children[0]!;
    expect(line.className).toContain("inline-flex");
    expect(line.className).toContain("max-w-full");
    expect(line.querySelector("svg.ah-icon")).toBeTruthy();
    expect(line.querySelector(".truncate")?.textContent).toBe("claude");
  });

  it("the priority column is as wide as its sorted header (88 px)", async () => {
    stubWidth(3000);
    renderList();
    await screen.findByRole("grid");
    const head = screen.getAllByRole("columnheader").find((h) => h.textContent?.startsWith("Priority"))!;
    expect(head.style.width).toBe("88px");
  });
});

describe("TaskList live rows", () => {
  it("a new row arrives without a reload: at the top with the pointer elsewhere it takes its place and pulses", async () => {
    screenHub({ LiveTasksQuery: () => liveAnswer([{ matches: true, task: node(13) }], 13) });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    emitChange();
    await waitFor(() => expect(rowIds()[0]).toBe("T13"), { timeout: 3000 });
    expect(rowEl("T13")!.className).toContain("ah-row--pulse");
    expect(screen.queryByText(/ new$/)).toBeNull();
    expect(hub.named("TaskListQuery")).toHaveLength(1);
    expect(hub.named("TaskListPaginationQuery")).toHaveLength(0);
  });

  it("while scrolled the row waits in '1 new'; the pill's click shows it", async () => {
    screenHub({
      LiveTasksQuery: () => liveAnswer([{ matches: true, task: node(13) }], 13),
      TaskListPaginationQuery: () => ({ data: page([node(13), ...twelve()], 13) }),
    });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    const scroller = document.querySelector<HTMLElement>(".ah-table-wrap")!;
    Object.defineProperty(scroller, "scrollTop", { configurable: true, writable: true, value: 300 });
    emitChange();
    const pill = await screen.findByRole("button", { name: "Show 1 new task (Home)" }, { timeout: 3000 });
    expect(pill.textContent).toBe("1 new");
    expect(rowEl("T13")).toBeNull();
    expect(rowIds()).toHaveLength(12);
    const footers = watchFooter();
    await userEvent.click(pill);
    await waitFor(() => expect(rowIds()[0]).toBe("T13"));
    footers.stop();
    expect(footers.seen.filter((s) => /^\d+ of \d+/.test(s))).toEqual(["12 of 13 · All projects", "13 of 13 · All projects"]);
    expect(scroller.scrollTop).toBe(0);
    expect(screen.queryByRole("button", { name: /Show 1 new/ })).toBeNull();
    expect(hub.named("TaskListPaginationQuery")).toHaveLength(1);
  });

  it("with the pointer over the list the row waits too, and Home shows it", async () => {
    screenHub({
      LiveTasksQuery: () => liveAnswer([{ matches: true, task: node(13) }], 13),
      TaskListPaginationQuery: () => ({ data: page([node(13), ...twelve()], 13) }),
    });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    const grid = screen.getByRole("grid");
    fireEvent.mouseEnter(grid);
    emitChange();
    await screen.findByRole("button", { name: "Show 1 new task (Home)" }, { timeout: 3000 });
    expect(rowEl("T13")).toBeNull();
    fireEvent.keyDown(grid, { key: "Home" });
    await waitFor(() => expect(rowIds()[0]).toBe("T13"));
    expect(screen.queryByRole("button", { name: /Show 1 new/ })).toBeNull();
  });
});

describe("TaskList inline edits", () => {
  const fresh = (o: Record<string, unknown>) => ({ data: { nodes: [node(12, o)] } });
  const priorityButton = () => within(rowEl("T12")!).getByRole("button", { name: /Priority P\d, change/ });

  it("a priority cell: one click on the chip opens its picker, one click on a level writes it", async () => {
    renderList({ TaskListPriorityMutation: () => ({ data: { updateTask: { id: "T12", priority: "P0", revision: 2, updatedAt: stamp(30) } } }) });
    await screen.findByRole("grid");
    await userEvent.click(priorityButton());
    const menu = await screen.findByRole("menu");
    expect(hub.named("TaskListPriorityMutation")).toHaveLength(0);
    await userEvent.click(within(menu).getByRole("menuitemradio", { name: /^P0/ }));
    await waitFor(() => expect(hub.named("TaskListPriorityMutation")).toHaveLength(1));
    expect(hub.named("TaskListPriorityMutation")[0]!.variables).toEqual({ id: "T12", revision: 1, priority: "P0" });
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("inline priority conflict resends when the field did not change", async () => {
    const answers = [conflict, { data: { updateTask: { id: "T12", priority: "P0", revision: 10, updatedAt: stamp(30) } } }];
    renderList({ TaskListPriorityMutation: () => answers.shift(), TaskListFreshQuery: () => fresh({ revision: 9, status: "IN_PROGRESS", storedStatus: "IN_PROGRESS" }) });
    await screen.findByRole("grid");
    await userEvent.click(priorityButton());
    await pick("menuitemradio", /^P0/);
    await waitFor(() => expect(hub.named("TaskListPriorityMutation")).toHaveLength(2));
    expect(hub.named("TaskListPriorityMutation").map((c) => c.variables)).toEqual([
      { id: "T12", revision: 1, priority: "P0" },
      { id: "T12", revision: 9, priority: "P0" },
    ]);
    await waitFor(() => expect(within(rowEl("T12")!).getByRole("button", { name: "Priority P0, change" })).toBeTruthy());
    expect(screen.queryByText(/meanwhile/)).toBeNull();
  });

  it("inline priority conflict shows the notice when the field did change, and Set again sends with the fresh revision", async () => {
    const answers = [conflict, { data: { updateTask: { id: "T12", priority: "P0", revision: 10, updatedAt: stamp(30) } } }];
    renderList({
      TaskListPriorityMutation: () => answers.shift(),
      TaskListFreshQuery: () => fresh({ revision: 9, priority: "P3", stats: { lastChange: { at: stamp(20), agent: "claude", session: "s-42" } } }),
    });
    await screen.findByRole("grid");
    await userEvent.click(priorityButton());
    await pick("menuitemradio", /^P0/);
    expect(await screen.findByText("Changed by claude meanwhile")).toBeTruthy();
    expect(hub.named("TaskListPriorityMutation")).toHaveLength(1);
    expect(within(rowEl("T12")!).getByRole("button", { name: "Priority P3, change" })).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Set again" }));
    await waitFor(() => expect(hub.named("TaskListPriorityMutation")).toHaveLength(2));
    expect(hub.named("TaskListPriorityMutation")[1]!.variables).toEqual({ id: "T12", revision: 9, priority: "P0" });
    await waitFor(() => expect(screen.queryByText(/meanwhile/)).toBeNull());
  });

  it("a status someone else changed meanwhile is not overwritten: the notice, then Set again", async () => {
    const answers = [conflict, { data: { setTaskStatus: { id: "T12", status: "IN_PROGRESS", storedStatus: "IN_PROGRESS", isBlocked: false, revision: 11, updatedAt: stamp(31), deferUntil: null } } }];
    renderList({
      useStatusChangeSetMutation: () => answers.shift(),
      useStatusChangeTaskQuery: () => ({
        data: { node: { __typename: "Task", id: "T12", status: "DONE", storedStatus: "DONE", isBlocked: false, revision: 9, stats: { lastChange: { at: stamp(20), agent: "claude", session: "s-42" } } } },
      }),
      TaskListFreshQuery: () => fresh({ revision: 9, status: "DONE", storedStatus: "DONE", stats: { lastChange: { at: stamp(20), agent: "claude", session: "s-42" } } }),
    });
    await screen.findByRole("grid");
    await userEvent.click(within(rowEl("T12")!).getByRole("button", { name: /Status: open, change/ }));
    await pick("menuitemradio", "in progress");
    expect(await screen.findByText("Changed by claude meanwhile")).toBeTruthy();
    expect(hub.named("useStatusChangeSetMutation")).toHaveLength(1);
    await userEvent.click(screen.getByRole("button", { name: "Set again" }));
    await waitFor(() => expect(hub.named("useStatusChangeSetMutation")).toHaveLength(2));
    expect(hub.named("useStatusChangeSetMutation")[1]!.variables).toMatchObject({ id: "T12", revision: 9, status: "IN_PROGRESS" });
  });
});

describe("TaskList selection and bulk", () => {
  it("a stale row in a bulk priority change keeps the selection and names it", async () => {
    renderList({
      BulkBarPriorityMutation: () => ({ errors: [{ message: "stale", extensions: { code: "CONFLICT", stale: [{ id: "T11", revision: 5 }] } }], data: null }),
      TaskListFreshQuery: () => ({ data: { nodes: [node(11, { revision: 5 })] } }),
    });
    await screen.findByRole("grid");
    fireEvent.click(rowEl("T12")!, { ctrlKey: true });
    fireEvent.click(rowEl("T11")!, { ctrlKey: true });
    expect(await screen.findByText("2 selected")).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: /Set priority/ }));
    await pick("menuitem", "P0");
    expect(await screen.findByText("DEMO-11 changed meanwhile: nothing was changed. Review it and apply again.")).toBeTruthy();
    expect(screen.getByText("2 selected")).toBeTruthy();
    await waitFor(() => expect(hub.named("TaskListFreshQuery")[0]?.variables).toEqual({ ids: ["T11"] }));
  });

  it("more than the bulk limit cannot be selected", async () => {
    hub = fakeHub({
      ProjectSwitcherQuery: () => projectsAnswer,
      TaskListQuery: () => ({ data: { ...page(twelve(), 12), taskLimits: { bulk: 2 } } }),
    });
    render(<ListHost />, { wrapper: hub.wrapper });
    await screen.findByRole("grid");
    fireEvent.click(rowEl("T12")!, { ctrlKey: true });
    fireEvent.click(rowEl("T11")!, { ctrlKey: true });
    fireEvent.click(rowEl("T10")!, { ctrlKey: true });
    expect(await screen.findByText("2 is the most at once")).toBeTruthy();
    expect(screen.getByText("2 selected")).toBeTruthy();
  });

  it("Shift+F10 opens the row's menu; Close as duplicate searches and sends closeAsDuplicate", async () => {
    renderList({
      CloseDuplicateDialogSearchQuery: () => ({
        data: { tasks: { edges: [{ node: { __typename: "Task", id: "T3", displayId: "DEMO-3", title: "The original" } }, { node: { __typename: "Task", id: "T12", displayId: "DEMO-12", title: "itself" } }] } },
      }),
      CloseDuplicateDialogMutation: () => ({ data: { closeAsDuplicate: { id: "T12", status: "DROPPED", storedStatus: "DROPPED", isBlocked: false, revision: 2, updatedAt: stamp(40) } } }),
    });
    await screen.findByRole("grid");
    const row = rowEl("T12")!;
    await userEvent.click(row.querySelector("td")!);
    fireEvent.keyDown(rowEl("T12")!, { key: "F10", shiftKey: true });
    expect(await screen.findByRole("menuitem", { name: "Open" })).toBeTruthy();
    await pick("menuitem", "Close as duplicate...");
    const dialog = await screen.findByRole("dialog", { name: "Close as duplicate" });
    const original = await within(dialog).findByRole("menuitemradio", { name: "DEMO-3 The original" }, { timeout: 3000 });
    expect(within(dialog).queryByRole("menuitemradio", { name: /DEMO-12/ })).toBeNull();
    await userEvent.click(original);
    await userEvent.click(original);
    await userEvent.click(within(dialog).getByRole("button", { name: /^Close as duplicate/ }));
    await waitFor(() => expect(hub.named("CloseDuplicateDialogMutation")).toHaveLength(1));
    expect(hub.named("CloseDuplicateDialogMutation")[0]!.variables).toEqual({ id: "T12", revision: 1, original: "DEMO-3" });
  });

  it("a right click opens the same menu; a closed task is not offered Close as duplicate, in the menu, the bulk bar or on Ctrl+D", async () => {
    renderList({ TaskListQuery: () => listAnswer([node(9, { status: "DONE", storedStatus: "DONE" }), node(8)], 2) });
    await screen.findByRole("grid");
    fireEvent.contextMenu(rowEl("T8")!, { clientX: 40, clientY: 50 });
    expect(await screen.findByRole("menuitem", { name: "Close as duplicate..." })).toBeTruthy();
    await userEvent.keyboard("{Escape}");
    fireEvent.contextMenu(rowEl("T9")!, { clientX: 40, clientY: 50 });
    expect(await screen.findByRole("menuitem", { name: "Open" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Close as duplicate..." })).toBeNull();
    await userEvent.keyboard("{Escape}");
    fireEvent.click(rowEl("T9")!, { ctrlKey: true });
    expect(await screen.findByText("1 selected")).toBeTruthy();
    expect(screen.queryByRole("button", { name: /Close as duplicate/ })).toBeNull();
    fireEvent.keyDown(document.body, { key: "d", ctrlKey: true });
    expect(screen.queryByRole("dialog", { name: "Close as duplicate" })).toBeNull();
  });

  it("in a read-only session the right-click menu offers no priority write, as no status write", async () => {
    setReadOnly(new Date(2026, 9, 6, 11, 12).toISOString(), new Date(2026, 9, 6, 10, 12));
    try {
      renderList();
      await screen.findByRole("grid");
      fireEvent.contextMenu(rowEl("T12")!, { clientX: 40, clientY: 50 });
      const p0 = await screen.findByRole("menuitem", { name: "P0" });
      expect(p0.getAttribute("aria-disabled")).toBe("true");
      expect(screen.getByRole("menuitem", { name: "done" }).getAttribute("aria-disabled")).toBe("true");
      await userEvent.click(p0);
      await userEvent.click(p0);
      expect(hub.named("TaskListPriorityMutation")).toHaveLength(0);
    } finally {
      readOnlySession.set(null);
    }
  });

  it("in a read-only session Alt+Insert opens no New task dialog and says why", async () => {
    renderList();
    await screen.findByRole("grid");
    toasts.set([]);
    setReadOnly(new Date(Date.now() + 3600_000).toISOString(), new Date());
    try {
      expect(fireEvent.keyDown(document.body, { key: "Insert", altKey: true })).toBe(false);
      expect(screen.queryByRole("dialog", { name: "New task" })).toBeNull();
      expect(toasts.get().map((x) => [x.tone, x.title])).toEqual([["info", "Read-only session."]]);
    } finally {
      readOnlySession.set(null);
    }
  });

  it("Ctrl+D with one task selected opens Close as duplicate", async () => {
    renderList();
    await screen.findByRole("grid");
    fireEvent.click(rowEl("T12")!, { ctrlKey: true });
    fireEvent.keyDown(document.body, { key: "d", ctrlKey: true });
    expect(await screen.findByRole("dialog", { name: "Close as duplicate" })).toBeTruthy();
  });

  it("Ctrl+D opens Close as duplicate by the physical key in a Cyrillic layout (the key types в)", async () => {
    renderList();
    await screen.findByRole("grid");
    fireEvent.click(rowEl("T12")!, { ctrlKey: true });
    fireEvent.keyDown(document.body, { key: "в", code: "KeyD", ctrlKey: true });
    expect(await screen.findByRole("dialog", { name: "Close as duplicate" })).toBeTruthy();
  });
});

describe("TaskList reload and replay", () => {
  it("a truncated backlog reads the list again: the new rows and the new total arrive in one render", async () => {
    screenHub({
      LiveTasksQuery: () => truncatedAnswer,
      TaskListPaginationQuery: () => ({
        data: page(
          Array.from({ length: 14 }, (_, i) => node(40 - i)),
          250,
          true,
        ),
      }),
    });
    renderScreen();
    await screen.findByText("12 of 12 · All projects");
    const footers = watchFooter();
    emitChange();
    await screen.findByText("14 of 250 · All projects · more rows load on scroll", {}, { timeout: 3000 });
    footers.stop();
    expect(rowIds()[0]).toBe("T40");
    expect(rowIds()).toHaveLength(14);
    expect(footers.seen.filter((s) => /^\d+ of \d+/.test(s))).toEqual(["12 of 12 · All projects", "14 of 250 · All projects · more rows load on scroll"]);
  });

  const sortOf = (n: number) => ({ projectKey: "DEMO", number: n, priority: "P2" as const, updatedAt: stamp(n), createdAt: stamp(n), rowId: n });
  const batch = (id: number, pulse: LiveBatch["pulse"], replay: boolean): LiveBatch => ({
    changed: [{ id: `T${id}`, matches: true, sort: sortOf(id) }],
    counts: { total: 12, byStatus: {}, byBoardColumn: {}, views: {}, waiting: 0 } as never,
    pulse,
    replay,
    at: Date.now(),
  });

  it("a replayed answer draws no fill: the stripe only while it is young, nothing once it is old", async () => {
    renderList();
    await screen.findByRole("grid");
    liveHub.emit(batch(5, { T5: "trace" }, true));
    expect(rowEl("T5")!.className).toContain("ah-row--trace");
    expect(rowEl("T5")!.className).not.toContain("ah-row--pulse");
    liveHub.emit(batch(6, {}, true));
    expect(rowEl("T6")!.className).not.toMatch(/ah-row--(pulse|trace|peak)/);
    liveHub.emit(batch(7, { T7: "pulse" }, false));
    expect(rowEl("T7")!.className).toContain("ah-row--pulse");
  });

  it("placeRows adds only the new edges: a page that reached the store since the last render stays", async () => {
    hub = fakeHub({
      TaskListQuery: () => listAnswer(twelve(), 112, true),
      TaskListFreshQuery: () => ({ data: { nodes: [node(13)] } }),
      TaskListPaginationQuery: () => ({ data: page([node(40), node(39)], 112) }),
    });
    const vars: ListVars = { filter: toFilterInput(parseTasksUrl("").filter), orderBy: "UPDATED_DESC" };
    await fetchQuery(hub.env, TaskListQueryNode, vars).toPromise();
    await fetchQuery(hub.env, TaskListFreshQueryNode, { ids: ["T13"] }).toPromise();
    await fetchQuery(hub.env, TaskListPaginationQueryNode, { ...vars, first: 100, after: "end" }).toPromise();
    const edges = () => {
      let ids: string[] = [];
      commitLocalUpdate(hub.env, (store) => {
        const conn = ConnectionHandler.getConnection(store.getRoot(), "TaskList_tasks", { filter: vars.filter, orderBy: vars.orderBy })!;
        ids = (conn.getLinkedRecords("edges") ?? []).map((e) => String(e?.getLinkedRecord("node")?.getDataID()));
      });
      return ids;
    };
    expect(edges()).toEqual([...twelve().map((n) => n.id), "T40", "T39"]);
    const rows = [13, ...twelve().map((n) => n.rowId)].map((n) => ({ id: `T${n}`, sort: sortOf(n) }));
    placeRows(hub.env, vars, rows);
    expect(edges()).toEqual(["T13", ...twelve().map((n) => n.id), "T40", "T39"]);
  });
});

describe("TaskList new task", () => {
  it("Alt+Insert opens the dialog; one idempotency key per opening, edited or not", async () => {
    const answers = [{ errors: [{ message: "hub unreachable" }], data: null }, { data: { createTask: { id: "T20", displayId: "DEMO-20" } } }];
    renderList({ NewTaskDialogMutation: () => answers.shift() });
    await screen.findByRole("grid");
    act(() => projectList.set({ items: [{ id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true }], capped: false }));
    fireEvent.keyDown(window, { key: "Insert", altKey: true });
    const dialog = await screen.findByRole("dialog", { name: "New task" });
    await userEvent.type(within(dialog).getByLabelText("Title"), "A new thing");
    await userEvent.click(within(dialog).getByRole("button", { name: /^Create/ }));
    expect(await within(dialog).findByText(/Not created/)).toBeTruthy();
    await userEvent.type(within(dialog).getByLabelText("Title"), " again");
    await userEvent.click(within(dialog).getByRole("button", { name: /^Create/ }));
    await waitFor(() => expect(hub.named("NewTaskDialogMutation")).toHaveLength(2));
    const [first, second] = hub.named("NewTaskDialogMutation").map((c) => c.variables as { key: string; input: Record<string, unknown> });
    expect(first!.key).toBe(second!.key);
    expect(first!.input).toMatchObject({ project: "DEMO", title: "A new thing", priority: "P2" });
    expect(second!.input).toMatchObject({ title: "A new thing again" });
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "New task" })).toBeNull());
  });

  it("a task needs a title", async () => {
    renderList();
    await screen.findByRole("grid");
    act(() => projectList.set({ items: [{ id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true }], capped: false }));
    fireEvent.keyDown(window, { key: "Insert", altKey: true });
    const dialog = await screen.findByRole("dialog", { name: "New task" });
    await userEvent.click(within(dialog).getByRole("button", { name: /^Create/ }));
    expect(await within(dialog).findByText("Give the task a title.")).toBeTruthy();
    expect(hub.named("NewTaskDialogMutation")).toHaveLength(0);
  });
});

describe("TaskList URL", () => {
  it("the selected row is the URL's task and a click on a row writes it", async () => {
    renderScreen("/tasks?task=DEMO-4");
    await screen.findByRole("grid");
    expect(rowEl("T4")!.getAttribute("aria-selected")).toBe("true");
    await userEvent.click(rowEl("T6")!.querySelector("td")!);
    expect(location$.get()).toBe("/tasks?task=DEMO-6");
  });

  it("a click on the selected row opens the task in the preview tab (one open rule with the board and Waiting)", async () => {
    renderList();
    await screen.findByRole("grid");
    await userEvent.click(rowEl("T6")!.querySelector("td")!);
    await userEvent.click(rowEl("T6")!.querySelector("td")!);
    await waitFor(() => expect(tabs.get().active).toBe("DEMO-6"));
    expect(tabs.get().open).toEqual([{ id: "DEMO-6", preview: true }]);
  });
});

describe("TaskList keys", () => {
  it("Alt+Insert typed inside a dialog or a field is theirs", async () => {
    renderList();
    await screen.findByRole("grid");
    const box = document.createElement("div");
    box.setAttribute("role", "dialog");
    const input = document.createElement("input");
    box.append(input);
    document.body.append(box);
    expect(fireEvent.keyDown(input, { key: "Insert", altKey: true })).toBe(true);
    box.remove();
    expect(screen.queryByRole("dialog", { name: "New task" })).toBeNull();
  });

  it("a sign-in after a failed read reads the list again", async () => {
    let fail = true;
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      session.set("signedIn");
      renderList({ TaskListQuery: () => (fail ? new Response("", { status: 401 }) : listAnswer(twelve(), 12)) });
      await screen.findByRole("button", { name: "Retry" });
      act(() => session.set("expired"));
      fail = false;
      act(() => newSession("signedIn"));
      expect(await screen.findByRole("grid")).toBeTruthy();
    } finally {
      errors.mockRestore();
      session.set("unknown");
    }
  });

  it("a read the unreachable hub cut reads again once the hub answers, logging nothing", async () => {
    let down = true;
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      renderList({
        TaskListQuery: () => {
          if (down) throw new TypeError("Failed to fetch");
          return listAnswer(twelve(), 12);
        },
      });
      await screen.findByText("The tasks could not be read.");
      act(() => reachable.set(false));
      down = false;
      act(() => reachable.set(true));
      expect(await screen.findByRole("grid")).toBeTruthy();
      expect(errors.mock.calls.filter(([first]) => first === "TaskList")).toEqual([]);
    } finally {
      errors.mockRestore();
      reachable.set(true);
    }
  });

  it("a read cut while the shell still thinks the hub is up marks it unreachable, and the next answer reads again", async () => {
    let down = true;
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      renderList({
        TaskListQuery: () => {
          if (down) throw new TypeError("Failed to fetch");
          return listAnswer(twelve(), 12);
        },
      });
      // The hub came back before the failed read reached the list: the banner never saw it go.
      await screen.findByText("The tasks could not be read.");
      expect(reachable.get()).toBe(false);
      down = false;
      act(() => reachable.set(true));
      expect(await screen.findByRole("grid")).toBeTruthy();
    } finally {
      errors.mockRestore();
      reachable.set(true);
    }
  });

  it("a read the hub refused is still logged", async () => {
    const errors = vi.spyOn(console, "error").mockImplementation(() => undefined);
    try {
      renderList({ TaskListQuery: () => new Response("", { status: 500 }) });
      await screen.findByRole("button", { name: "Retry" });
      expect(errors.mock.calls.some(([first]) => first === "TaskList")).toBe(true);
    } finally {
      errors.mockRestore();
      reachable.set(true);
    }
  });
});

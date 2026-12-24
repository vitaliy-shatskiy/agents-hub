import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useEffect } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { location$, navigate, placeOf } from "../routes";
import { changeBus } from "../shell/changeBus";
import { newSession, session } from "../state";
import { projectList } from "../shell/ProjectSwitcher";
import { scopeKey, waitingNow } from "../shell/WaitingCounter";
import { deferred, fakeHub, type HubHandlers } from "./fakeHub";
import { liveBatchMs, type LiveBatch } from "./live";
import { closeTab, tabs } from "./tabs";
import { panes, TasksScreen, type LiveFeed, type TasksPaneProps } from "./TasksScreen";
import { waitingSelection } from "./WaitingIsland";

const project = (key: string, name: string, colourSlot: number | null, confirmed: boolean) => ({ id: `P-${key}`, key, name, colourSlot, work: false, confirmed });
const projectsAnswer = {
  data: {
    projects: {
      edges: [project("DEMO", "DemoSandbox", 3, true), project("SB", "sample-bench", null, false)].map((node) => ({ node })),
      pageInfo: { hasNextPage: false },
    },
  },
};
const countsAnswer = {
  data: {
    viewCounts: ["waiting", "ready", "in-progress", "blocked", "by-agent", "recent"].map((view, i) => ({ view, count: i + 1 })),
    waitingForMe: { totalCount: 1 },
  },
};

const inspected = (code: string) => ({
  id: `T-${code}`,
  displayId: code,
  title: `Title of ${code}`,
  status: "OPEN",
  priority: "P2",
  deferUntil: null,
  blockedReason: [],
  type: "Task",
  size: null,
  hours: null,
  labels: [],
  updatedAt: "2026-10-06T08:15:00Z",
  dueAt: null,
  project: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
});
const liveAnswer = (untilSeq: number, total = 9) => ({
  data: {
    changedTasks: { untilSeq, truncated: false, tasks: [] },
    taskCounts: { total, byStatus: [{ status: "BLOCKED", count: total }], byBoardColumn: [{ status: "BLOCKED", count: total }] },
    viewCounts: [{ view: "blocked", count: 9 }],
    waitingForMe: { totalCount: 0 },
  },
});
const taskEvent = (seq: number, truncated = false) => ({ seq, truncated, entity: truncated ? null : "task", entityId: 1, op: "update", at: "2026-10-09T10:00:00Z", agent: null, session: null });
/** Runs the live batch timer on fake time, which stays on until `afterEach`: switching back drops pending timers
 * and stalls the feed. `shouldAdvanceTime` because `waitFor` waits on setTimeout. */
async function emitLive(...events: ReturnType<typeof taskEvent>[]) {
  if (!vi.isFakeTimers()) vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"], shouldAdvanceTime: true });
  act(() => {
    for (const e of events) changeBus.emit(e);
  });
  await act(() => vi.advanceTimersByTimeAsync(liveBatchMs));
}
let hub: ReturnType<typeof fakeHub>;
let confirmAnswer: ReturnType<typeof deferred<unknown>>;

const handlers = (): HubHandlers => ({
  ProjectSwitcherQuery: () => projectsAnswer,
  TaskTreeCountsQuery: () => countsAnswer,
  TaskInspectorConfirmMutation: () => confirmAnswer.promise,
  LiveTasksQuery: (v) => liveAnswer(Number(v.untilSeq)),
  TaskInspectorTaskQuery: (v) => ({ data: { task: inspected(String(v.code)) } }),
});

beforeEach(() => {
  projectList.set(null); // A project confirmed by an earlier test would otherwise stay confirmed in the shared list.
  waitingNow.set(null);
  confirmAnswer = deferred<unknown>();
  hub = fakeHub(handlers());
  Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
});
afterEach(() => {
  vi.useRealTimers(); // `emitLive` leaves fake time on.
  navigate("/", true);
  for (const x of tabs.get().open) closeTab(x.id);
  waitingSelection.set(null);
  session.set("unknown");
});

function renderAt(loc: string) {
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

const treeNode = (c: HTMLElement, key: string) => c.querySelector<HTMLElement>(`[data-node="p:${key}"]`)!;

describe("TasksScreen", () => {
  it("B switches list and board keeping the filter and the selection", () => {
    renderAt("/tasks?project=DEMO&task=DEMO-1");
    expect(screen.getByRole("radio", { name: "List" }).getAttribute("aria-checked")).toBe("true");
    act(() => void fireEvent.keyDown(document.body, { key: "b" }));
    expect(location$.get()).toBe("/tasks?project=DEMO&view=board&task=DEMO-1");
    expect(screen.getByRole("radio", { name: "Board" }).getAttribute("aria-checked")).toBe("true");
    act(() => void fireEvent.keyDown(document.body, { key: "B" }));
    expect(location$.get()).toBe("/tasks?project=DEMO&task=DEMO-1");
    // By the physical key on a Cyrillic layout.
    act(() => void fireEvent.keyDown(document.body, { key: "и", code: "KeyB" }));
    expect(location$.get()).toBe("/tasks?project=DEMO&view=board&task=DEMO-1");
  });

  it("B on a card tab leaves the hidden list's view alone", async () => {
    renderAt("/tasks/DEMO-7?project=DEMO");
    await waitFor(() => expect(tabs.get().active).toBe("DEMO-7"));
    act(() => void fireEvent.keyDown(document.body, { key: "b" }));
    expect(location$.get()).toBe("/tasks/DEMO-7?project=DEMO");
  });

  it("a sign-in after a failed tree read reads the counts again", async () => {
    let fail = true;
    hub = fakeHub({ ...handlers(), TaskTreeCountsQuery: () => (fail ? new Response("", { status: 401 }) : countsAnswer) });
    session.set("signedIn");
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(hub.named("TaskTreeCountsQuery")).toHaveLength(1));
    act(() => session.set("expired"));
    fail = false;
    act(() => newSession("signedIn"));
    await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.textContent).toContain("4"));
  });

  it("B typed into a field is text, not a switch", () => {
    const { container } = renderAt("/tasks");
    const input = document.createElement("input");
    container.append(input);
    act(() => void fireEvent.keyDown(input, { key: "b" }));
    expect(location$.get()).toBe("/tasks");
    act(() => void fireEvent.keyDown(input, { key: "и", code: "KeyB" })); // A Cyrillic letter typed in a field is text.
    expect(location$.get()).toBe("/tasks");
    // Positive control: off the field the same key switches.
    act(() => void fireEvent.keyDown(document.body, { key: "и", code: "KeyB" }));
    expect(location$.get()).toBe("/tasks?view=board");
  });

  it("at 1599 px the left column collapses, at 1600 it is open", async () => {
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1599 });
    const first = renderAt("/tasks");
    expect(screen.queryByRole("tree")).toBeNull();
    expect(screen.getByRole("button", { name: "Expand Projects and views" })).toBeTruthy();
    first.unmount();
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1600 });
    renderAt("/tasks");
    expect(await screen.findByRole("tree")).toBeTruthy();
  });

  it("the tree counts come from viewCounts of the scope", async () => {
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.textContent).toContain("4"));
    expect(hub.named("TaskTreeCountsQuery")[0]!.variables).toEqual({ projects: ["DEMO"], org: "ALL" });
  });

  it("an unconfirmed project shows Confirm project in the inspector and the tree menu", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(treeNode(container, "SB")).toBeTruthy());
    expect(treeNode(container, "SB").textContent).toContain("unconfirmed");
    await userEvent.click(treeNode(container, "SB"));
    const section = await screen.findByRole("region", { name: "Project not confirmed" });
    expect(within(section).getByRole("button", { name: "Confirm project" })).toBeTruthy();
    fireEvent.contextMenu(treeNode(container, "SB"), { clientX: 40, clientY: 80 });
    expect(await screen.findByRole("menuitem", { name: "Confirm project" })).toBeTruthy();
  });

  it("confirm sends confirmProject and the badge takes the answer's slot", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(treeNode(container, "SB")).toBeTruthy());
    await userEvent.click(treeNode(container, "SB"));
    await userEvent.click(await screen.findByRole("button", { name: "Confirm project" }));
    await waitFor(() => expect(hub.named("TaskInspectorConfirmMutation")).toHaveLength(1));
    expect(hub.named("TaskInspectorConfirmMutation")[0]!.variables).toEqual({ id: "P-SB" });
    expect(treeNode(container, "SB").querySelector(".ah-project-4")).toBeNull();
    await actAsync(() => confirmAnswer.resolve({ data: { confirmProject: { ...project("SB", "sample-bench", 4, true) } } }));
    await waitFor(() => expect(treeNode(container, "SB").querySelector(".ah-swatch.ah-project-4")).not.toBeNull());
    expect(treeNode(container, "SB").textContent).not.toContain("unconfirmed");
    expect(screen.queryByRole("button", { name: "Confirm project" })).toBeNull();
  });

  it("a confirmed project offers no Confirm project", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(treeNode(container, "DEMO")).toBeTruthy());
    await userEvent.click(treeNode(container, "DEMO"));
    await screen.findByText("DemoSandbox", { selector: ".ah-inspector__title" });
    expect(screen.queryByRole("button", { name: "Confirm project" })).toBeNull();
    fireEvent.contextMenu(treeNode(container, "DEMO"), { clientX: 40, clientY: 80 });
    expect(await screen.findByRole("menuitem", { name: "Show its tasks" })).toBeTruthy();
    expect(screen.queryByRole("menuitem", { name: "Confirm project" })).toBeNull();
  });
  it("one live request per batch updates the tree and the list pane from the same answer", async () => {
    const got: LiveBatch[] = [];
    function Probe(p: TasksPaneProps) {
      useEffect(() => p.live.on((b) => got.push(b)), [p.live]);
      return <span data-testid="pane-total">{p.counts?.total ?? "none"}</span>;
    }
    const saved = panes.list;
    panes.list = Probe;
    try {
      const { container } = renderAt("/tasks?project=DEMO");
      await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.textContent).toContain("4"));
      await emitLive(taskEvent(41), taskEvent(42));
      await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.textContent).toContain("9"));
      expect(screen.getByTestId("pane-total").textContent).toBe("9");
      expect(got).toHaveLength(1);
      expect(got[0]!.counts.views.blocked).toBe(9);
      expect(hub.named("LiveTasksQuery")).toHaveLength(1);
    } finally {
      panes.list = saved;
    }
  });

  it("with a card tab open the tree counts still update", async () => {
    const { container } = renderAt("/tasks/DEMO-7?project=DEMO");
    await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.textContent).toContain("4"));
    expect(tabs.get().active).toBe("DEMO-7");
    await emitLive(taskEvent(43));
    await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.textContent).toContain("9"));
  });

  it("the inspector shows the active card, then the selected row, then a project of the tree", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(treeNode(container, "SB")).toBeTruthy());
    await userEvent.click(treeNode(container, "SB"));
    await screen.findByRole("region", { name: "Project not confirmed" });
    act(() => navigate("/tasks?task=DEMO-1"));
    expect(await screen.findByText("Title of DEMO-1", { selector: ".ah-inspector__title" })).toBeTruthy();
    expect(treeNode(container, "SB").getAttribute("aria-selected")).toBe("false");
    await userEvent.click(treeNode(container, "SB"));
    await screen.findByRole("region", { name: "Project not confirmed" });
    expect(location$.get()).toBe("/tasks?node=p%3ASB");
    act(() => navigate("/tasks/DEMO-2"));
    expect(await screen.findByText("Title of DEMO-2", { selector: ".ah-inspector__title" })).toBeTruthy();
  });

  it("a card selected in Waiting for you takes the inspector until a row is selected", async () => {
    renderAt("/tasks");
    act(() => waitingSelection.set({ id: "T-DEMO-5", code: "DEMO-5", title: "Waiting task", revision: 1, question: "Ship it?", contextNote: null, blocks: [] }));
    expect(await screen.findByText("Waiting task", { selector: ".ah-inspector__title" })).toBeTruthy();
    expect(screen.getByText("Ship it?")).toBeTruthy();
    act(() => navigate("/tasks?task=DEMO-1"));
    expect(await screen.findByText("Title of DEMO-1", { selector: ".ah-inspector__title" })).toBeTruthy();
    expect(screen.queryByText("Ship it?")).toBeNull();
  });

  it("a project picked in the tree takes the inspector from a Waiting card", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(treeNode(container, "SB")).toBeTruthy());
    act(() => waitingSelection.set({ id: "T-DEMO-5", code: "DEMO-5", title: "Waiting task", revision: 1, question: "Ship it?", contextNote: null, blocks: [] }));
    expect(await screen.findByText("Waiting task", { selector: ".ah-inspector__title" })).toBeTruthy();
    await userEvent.click(treeNode(container, "SB"));
    await screen.findByRole("region", { name: "Project not confirmed" });
    expect(screen.queryByText("Ship it?")).toBeNull();
    expect(waitingSelection.get()).toBeNull();
  });

  it("the inspector's task follows a live answer that changes it", async () => {
    const renamed = {
      ...inspected("DEMO-1"),
      title: "Renamed by an agent",
      rowId: 1,
      type: "task",
      storedStatus: "OPEN",
      isBlocked: false,
      size: null,
      hours: null,
      labels: [],
      waitingForOwner: false,
      dueAt: null,
      revision: 4,
      work: false,
      createdAt: "2026-10-01T10:00:00Z",
      updatedAt: "2026-10-09T10:00:00Z",
      stats: { lastChange: { at: "2026-10-09T10:00:00Z", agent: "claude", session: null } },
    };
    hub = fakeHub({
      ...handlers(),
      LiveTasksQuery: (v) => {
        const a = liveAnswer(Number(v.untilSeq));
        return { data: { ...a.data, changedTasks: { ...a.data.changedTasks, tasks: [{ matches: true, task: renamed }] } } };
      },
    });
    renderAt("/tasks?task=DEMO-1");
    await screen.findByText("Title of DEMO-1", { selector: ".ah-inspector__title" });
    await emitLive(taskEvent(41));
    expect(await screen.findByText("Renamed by an agent", { selector: ".ah-inspector__title" })).toBeTruthy();
  });
});

describe("TasksScreen - live state keyed by scope and filter", () => {
  const seen: { feed: LiveFeed | null } = { feed: null };
  function Probe(p: TasksPaneProps) {
    seen.feed = p.live;
    return <span data-testid="pane-total">{p.counts?.total ?? "none"}</span>;
  }
  const paneTotal = () => screen.getByTestId("pane-total").textContent;
  const blockedCount = (c: HTMLElement) => c.querySelector('[data-node="v:blocked"]')?.textContent ?? "";
  let saved: typeof panes.list;
  beforeEach(() => {
    saved = panes.list;
    panes.list = Probe;
    seen.feed = null;
  });
  afterEach(() => void (panes.list = saved));

  it("a filter-only change shows the new filter's counts only, never the old total", async () => {
    let total = 9;
    hub = fakeHub({ ...handlers(), LiveTasksQuery: (v) => liveAnswer(Number(v.untilSeq), total) });
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(blockedCount(container)).toContain("4"));
    await emitLive(taskEvent(41));
    await waitFor(() => expect(paneTotal()).toBe("9"));
    act(() => navigate("/tasks?project=DEMO&ready=1"));
    expect(paneTotal()).toBe("none");
    total = 3;
    await emitLive(taskEvent(42));
    await waitFor(() => expect(paneTotal()).toBe("3"));
  });

  it("a pane that subscribes after an answer gets it on subscribe; after a filter change it gets none", async () => {
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(blockedCount(container)).toContain("4"));
    await emitLive(taskEvent(41));
    await waitFor(() => expect(paneTotal()).toBe("9"));
    const first: LiveBatch[] = [];
    seen.feed!.on((b) => first.push(b));
    await emitLive(taskEvent(42));
    await waitFor(() => expect(first.some((b) => !b.replay)).toBe(true));
    const delivered = first.find((b) => !b.replay)!;
    const late: LiveBatch[] = [];
    const off = seen.feed!.on((b) => late.push(b));
    expect(late).toHaveLength(1);
    expect(late[0]!.counts.total).toBe(9);
    expect(late[0]!.replay).toBe(true);
    expect(late[0]!.at).toBe(delivered.at);
    off();
    act(() => navigate("/tasks?project=DEMO&ready=1"));
    const later: LiveBatch[] = [];
    seen.feed!.on((b) => later.push(b))();
    expect(later).toHaveLength(0);
  });

  it("a backlog the hub capped clears the live counts until the next answer", async () => {
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(blockedCount(container)).toContain("4"));
    await emitLive(taskEvent(41));
    await waitFor(() => expect(paneTotal()).toBe("9"));
    act(() => changeBus.emit(taskEvent(50, true)));
    expect(paneTotal()).toBe("none");
  });

  it("selecting a row under the recent view keeps the live key: the answer out applies and nothing is asked again", async () => {
    const held = deferred<unknown>();
    hub = fakeHub({ ...handlers(), LiveTasksQuery: () => held.promise });
    const { container } = renderAt("/tasks?saved=recent");
    await waitFor(() => expect(blockedCount(container)).toContain("4"));
    await emitLive(taskEvent(41));
    await waitFor(() => expect(hub.named("LiveTasksQuery")).toHaveLength(1));
    act(() => navigate("/tasks?saved=recent&task=DEMO-1"));
    await actAsync(() => held.resolve(liveAnswer(41)));
    await waitFor(() => expect(paneTotal()).toBe("9"));
    expect(hub.named("LiveTasksQuery")).toHaveLength(1);
  });

  it("after a scope change the tree shows no counts of the old scope", async () => {
    const ib = deferred<unknown>();
    hub = fakeHub({ ...handlers(), TaskTreeCountsQuery: (v) => ((v.projects as string[] | null)?.[0] === "SB" ? ib.promise : countsAnswer) });
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(blockedCount(container)).toContain("4"));
    act(() => navigate("/tasks?project=SB"));
    await waitFor(() => expect(hub.named("TaskTreeCountsQuery")).toHaveLength(2));
    expect(container.querySelector('[data-node="v:blocked"]')).not.toBeNull();
    expect(blockedCount(container)).not.toContain("4");
  });

  it("a tree read of the old scope answering late leaves the new scope's waiting count", async () => {
    const cs = deferred<unknown>();
    hub = fakeHub({ ...handlers(), TaskTreeCountsQuery: (v) => ((v.projects as string[] | null)?.[0] === "DEMO" ? cs.promise : countsAnswer) });
    renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(hub.named("TaskTreeCountsQuery")).toHaveLength(1));
    act(() => navigate("/tasks?project=SB"));
    const ib = scopeKey({ projects: ["SB"], org: "all" });
    await waitFor(() => expect(waitingNow.get()?.scope).toBe(ib));
    await actAsync(() => cs.resolve(countsAnswer));
    expect(waitingNow.get()?.scope).toBe(ib);
  });

  it("a refetch's tree read of the old scope answering late never shows in the tree", async () => {
    let csReads = 0;
    const late = deferred<unknown>();
    const ibCounts = { data: { ...countsAnswer.data, viewCounts: countsAnswer.data.viewCounts.map((c) => ({ ...c, count: 7 })) } };
    hub = fakeHub({
      ...handlers(),
      TaskTreeCountsQuery: (v) => ((v.projects as string[] | null)?.[0] === "SB" ? ibCounts : csReads++ === 0 ? countsAnswer : late.promise),
    });
    const { container } = renderAt("/tasks?project=DEMO");
    await waitFor(() => expect(blockedCount(container)).toContain("4"));
    act(() => changeBus.emit(taskEvent(50, true)));
    await waitFor(() => expect(hub.named("TaskTreeCountsQuery")).toHaveLength(2));
    act(() => navigate("/tasks?project=SB"));
    await waitFor(() => expect(blockedCount(container)).toContain("7"));
    await actAsync(() => late.resolve(countsAnswer));
    expect(blockedCount(container)).toContain("7");
  });

  it("the tree's selected view follows the URL's saved view", async () => {
    const { container } = renderAt("/tasks?saved=blocked");
    await waitFor(() => expect(container.querySelector('[data-node="v:blocked"]')?.getAttribute("aria-selected")).toBe("true"));
    act(() => navigate("/tasks?saved=waiting"));
    expect(container.querySelector('[data-node="v:waiting"]')?.getAttribute("aria-selected")).toBe("true");
    expect(container.querySelector('[data-node="v:blocked"]')?.getAttribute("aria-selected")).toBe("false");
    act(() => navigate("/tasks"));
    expect(container.querySelector('[data-node="v:waiting"]')?.getAttribute("aria-selected")).toBe("false");
  });
});

describe("TasksScreen left column", () => {
  let saved: typeof panes.waiting;
  beforeEach(() => {
    saved = panes.waiting;
    panes.waiting = () => <section aria-label="Waiting probe" />;
  });
  afterEach(() => void (panes.waiting = saved));

  const node = (c: HTMLElement, id: string) => c.querySelector<HTMLElement>(`[data-node="${id}"]`)!;
  const isSelected = (c: HTMLElement, id: string) => node(c, id)?.getAttribute("aria-selected") === "true";

  it.each([1920, 1599])("the tree is the column's top pane and Waiting for you sits under it at %i px", (w) => {
    Object.defineProperty(window, "innerWidth", { configurable: true, value: w });
    renderAt("/tasks");
    const tree = screen.getByRole("region", { name: "Projects and views" });
    const waiting = screen.getByRole("region", { name: "Waiting probe" });
    expect(tree.compareDocumentPosition(waiting) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    if (w >= 1920) expect(screen.getByRole("separator", { name: "Resize Waiting for you" })).toBeTruthy();
  });

  it("a second click on the selected view returns to the default list, the top item selected", async () => {
    const { container } = renderAt("/tasks?saved=waiting");
    await waitFor(() => expect(isSelected(container, "v:waiting")).toBe(true));
    await userEvent.click(node(container, "v:waiting"));
    expect(location$.get()).toBe("/tasks");
    expect(isSelected(container, "all")).toBe(true);
    expect(isSelected(container, "v:waiting")).toBe(false);
  });

  it("Esc in the tree returns to the default list of the project scope", async () => {
    const { container } = renderAt("/tasks?project=DEMO&saved=waiting");
    await waitFor(() => expect(isSelected(container, "v:waiting")).toBe(true));
    act(() => node(container, "v:waiting").focus());
    await userEvent.keyboard("{Escape}");
    expect(location$.get()).toBe("/tasks?project=DEMO");
    expect(isSelected(container, "p:DEMO")).toBe(true);
    expect(document.activeElement).toBe(node(container, "p:DEMO"));
  });

  it("the top item (All projects) returns to the default list in one history entry", async () => {
    const { container } = renderAt("/tasks?saved=waiting");
    await waitFor(() => expect(isSelected(container, "v:waiting")).toBe(true));
    const before = history.length;
    await userEvent.click(node(container, "all"));
    expect(location$.get()).toBe("/tasks");
    expect(isSelected(container, "all")).toBe(true);
    expect(history.length).toBe(before + 1);
  });

  it("the project scope's node returns to the project's default list", async () => {
    const { container } = renderAt("/tasks?project=DEMO&saved=blocked");
    await waitFor(() => expect(isSelected(container, "v:blocked")).toBe(true));
    await userEvent.click(node(container, "p:DEMO"));
    expect(location$.get()).toBe("/tasks?project=DEMO&node=p%3ADEMO");
    expect(isSelected(container, "p:DEMO")).toBe(true);
  });

  it("a project picked in the tree is in the URL: Back and Forward bring the pick back", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(node(container, "p:SB")).not.toBeNull());
    await userEvent.click(node(container, "p:SB"));
    expect(location$.get()).toBe("/tasks?node=p%3ASB");
    await screen.findByRole("region", { name: "Project not confirmed" });
    act(() => navigate("/tasks", true));
    expect(isSelected(container, "all")).toBe(true);
    expect(isSelected(container, "p:SB")).toBe(false);
    act(() => navigate("/tasks?node=p%3ASB", true));
    expect(isSelected(container, "p:SB")).toBe(true);
    await screen.findByRole("region", { name: "Project not confirmed" });
  });

  it("picking the view already shown pushes no second entry", async () => {
    const { container } = renderAt("/tasks");
    await waitFor(() => expect(node(container, "v:ready")).not.toBeNull());
    await userEvent.click(node(container, "v:ready"));
    expect(location$.get()).toBe("/tasks?saved=ready");
    const before = history.length;
    act(() => navigate("/tasks?saved=ready"));
    expect(history.length).toBe(before);
  });
});

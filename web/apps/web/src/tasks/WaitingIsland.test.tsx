import { actAsync } from "../testing/actAsync";
// @vitest-environment jsdom
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { parseTasksUrl, type TasksUrl } from "@agentshub/core/tasks/filter";
import { scopeKey, WaitingCounter, waitingNow } from "../shell/WaitingCounter";
import { newSession, session, useStore } from "../state";
import { closeTab, tabs } from "./tabs";
import { deferred, fakeHub } from "./fakeHub";
import type { LiveBatch, LiveCounts } from "./live";
import type { TasksPaneProps } from "./TasksScreen";
import { WaitingIsland, waitingSelection } from "./WaitingIsland";

interface Item {
  id: string;
  code: string;
  title: string;
  revision: number;
  question: string | null;
  contextNote: string | null;
  blocks?: { code: string; title: string }[];
  /** Tasks this one waits for: never listed as blocked by it. */
  waitsFor?: { code: string; title: string }[];
  /** Tasks whose waits-for link points at this one: they wait on it, so it blocks them. */
  waitedOnBy?: { code: string; title: string }[];
  askedByOwner?: boolean;
  session?: string;
}

const item = (n: number, over: Partial<Item> = {}): Item => ({ id: `T${n}`, code: `DEMO-${n}`, title: `Task ${n}`, revision: n, question: `Question ${n}?`, contextNote: null, ...over });

const edge = (i: Item, at: number) => ({
  cursor: `c${at}`,
  node: {
    since: "2026-10-09T08:30:00Z",
    askedBy: { at: "2026-10-09T08:30:00Z", agent: i.askedByOwner ? "owner" : "claude", session: i.session ?? "s-42", account: null },
    question: i.question,
    contextNote: i.contextNote,
    task: {
      id: i.id,
      displayId: i.code,
      title: i.title,
      priority: "P1",
      revision: i.revision,
      work: false,
      project: { key: "DEMO", colourSlot: 3 },
      links: {
        items: [
          ...(i.blocks ?? []).map((b) => ({ type: "blocks", outgoing: true, readiness: true, otherDisplayId: b.code, other: { title: b.title } })),
          ...(i.waitsFor ?? []).map((b) => ({ type: "waits-for", outgoing: true, readiness: true, otherDisplayId: b.code, other: { title: b.title } })),
          ...(i.waitedOnBy ?? []).map((b) => ({ type: "waits-for", outgoing: false, readiness: true, otherDisplayId: b.code, other: { title: b.title } })),
          { type: "blocks", outgoing: false, readiness: true, otherDisplayId: "DEMO-900", other: { title: "Blocks me" } },
        ],
      },
    },
  },
});

let waiting: Item[];
let total: number;
let hub: ReturnType<typeof fakeHub>;
let mutationAnswer: (v: Record<string, unknown>) => unknown;
let taskAnswer: (v: Record<string, unknown>) => unknown;

const page = (v: Record<string, unknown>) => {
  const from = typeof v.after === "string" ? Number(v.after.slice(1)) + 1 : 0;
  const rows = waiting.slice(from, from + Number(v.first));
  return {
    data: {
      waitingForMe: {
        totalCount: total,
        pageInfo: { hasNextPage: from + rows.length < waiting.length, endCursor: rows.length ? `c${from + rows.length - 1}` : null },
        edges: rows.map((r, k) => edge(r, from + k)),
      },
    },
  };
};

const counts = (n: number): LiveCounts => ({ total: 0, byStatus: {} as never, byBoardColumn: {} as never, views: {} as never, waiting: n });

function feed() {
  const batch = new Set<(b: LiveBatch) => void>();
  const refetch = new Set<() => void>();
  return {
    live: {
      on: (fn: (b: LiveBatch) => void) => (batch.add(fn), () => void batch.delete(fn)),
      onRefetch: (fn: () => void) => (refetch.add(fn), () => void refetch.delete(fn)),
    },
    emit: (b: Partial<LiveBatch> & { waiting?: number }) => act(() => batch.forEach((fn) => fn({ changed: b.changed ?? [], pulse: {}, counts: counts(b.waiting ?? total), replay: false, at: Date.now() }))),
    refetch: () => act(() => refetch.forEach((fn) => fn())),
  };
}

const setUrl = vi.fn();
let f: ReturnType<typeof feed>;

function props(over: Partial<TasksUrl> = {}): TasksPaneProps {
  const url = { ...parseTasksUrl(""), ...over };
  return { url, filter: url.filter, setUrl, scopeName: "All projects", active: true, live: f.live, counts: null };
}

function ToolbarCounter() {
  const w = useStore(waitingNow);
  return <WaitingCounter count={w?.scope === scopeKey({ projects: null, org: "all" }) ? w.count : 0} onOpen={() => undefined} />;
}

function mount(over: Partial<TasksUrl> = {}) {
  return render(
    <>
      <ToolbarCounter />
      <WaitingIsland {...props(over)} />
    </>,
    { wrapper: hub.wrapper },
  );
}

const card = (code: string) => screen.getByRole("article", { name: new RegExp(`^${code},`) });
const toolbar = () => document.querySelector<HTMLElement>('[data-toolbar="waiting"]');

beforeEach(() => {
  waiting = [item(1), item(2, { contextNote: "Seen on the nightly run", blocks: [{ code: "DEMO-7", title: "Ship it" }], waitsFor: [{ code: "DEMO-6", title: "I wait for it" }], waitedOnBy: [{ code: "DEMO-8", title: "Waits for me" }] })];
  total = 2;
  f = feed();
  setUrl.mockReset();
  waitingSelection.set(null);
  waitingNow.set(null);
  mutationAnswer = (v) => ({ data: { answerWaiting: { id: String(v.id), status: "DONE", labels: [], waitingForOwner: false, revision: Number(v.revision) + 1 } } });
  taskAnswer = (v) => ({
    data: { node: { __typename: "Task", id: String(v.id), title: "x", status: "DONE", labels: [], waitingForOwner: false, revision: 9, stats: { lastChange: { at: "2026-10-09T09:00:00Z", agent: "claude", session: "s-7" } } } },
  });
  hub = fakeHub({
    WaitingIslandQuery: page,
    AnswerDialogMutation: (v) => mutationAnswer(v),
    AnswerDialogTaskQuery: (v) => taskAnswer(v),
  });
});
afterEach(() => {
  for (const x of tabs.get().open) closeTab(x.id);
});

describe("WaitingIsland", () => {
  it("count = waitingForMe totalCount, toolbar counter equal", async () => {
    total = 7;
    mount();
    const island = await screen.findByRole("region", { name: "Waiting for you" });
    await waitFor(() => expect(within(island).getByText("7")).toBeTruthy());
    expect(hub.named("WaitingIslandQuery")[0]!.variables).toEqual({ projects: null, org: "ALL", first: 50, after: null });
    expect(toolbar()!.textContent).toBe("7");
    expect(within(island).getAllByRole("article")).toHaveLength(2);
  });

  it("an answer moves the task out and both counts drop by one", async () => {
    mount();
    const island = await screen.findByRole("region", { name: "Waiting for you" });
    await waitFor(() => expect(within(island).getAllByRole("article")).toHaveLength(2));
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Question 1?")).toBeTruthy();
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Your answer" }), "Go ahead");
    waiting = [waiting[1]!];
    total = 1;
    await userEvent.click(within(dialog).getByRole("button", { name: "Answer and close" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(hub.named("AnswerDialogMutation").map((c) => c.variables)).toEqual([{ id: "T1", revision: 1, note: "Go ahead", outcome: "DONE" }]);
    await waitFor(() => expect(within(island).queryAllByRole("article")).toHaveLength(1));
    expect(within(island).queryByText("Task 1")).toBeNull();
    expect(within(island).getByText("1")).toBeTruthy();
    expect(toolbar()!.textContent).toBe("1");
  });

  it("the answer dialog's buttons: Cancel, Drop, Answer keep open, Answer and close (primary, Ctrl+Enter), each saying what happens", async () => {
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    const footer = [...dialog.querySelectorAll<HTMLButtonElement>(".ah-dialog__footer button")];
    expect(footer.map((b) => b.textContent)).toEqual(["CancelEsc", "Drop", "Answer, keep open", "Answer and close"]);
    const tips = ["Close without answering; the task keeps waiting", "Save the answer and drop the task", "Save the answer; the task stays open", "Save the answer and close the task as done"];
    expect(footer.map((b) => b.getAttribute("aria-description"))).toEqual(tips);
    expect(footer.map((b) => b.getAttribute("title"))).toEqual(tips);
    expect(footer[3]!.className).toContain("ah-btn--primary");
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Your answer" }), "Go ahead");
    await userEvent.keyboard("{Control>}{Enter}{/Control}");
    await waitFor(() => expect(hub.named("AnswerDialogMutation").map((c) => c.variables.outcome)).toEqual(["DONE"]));
  });

  it("the answer dialog lists the context note and the blocked tasks", async () => {
    mount();
    await screen.findByRole("article", { name: /^DEMO-2,/ });
    await userEvent.click(within(card("DEMO-2")).getByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Seen on the nightly run")).toBeTruthy();
    expect(within(dialog).getByText("DEMO-7")).toBeTruthy();
    expect(within(dialog).getByText("Ship it")).toBeTruthy();
    // An incoming waits-for link also means this task blocks the other one.
    expect(within(dialog).getByText("DEMO-8")).toBeTruthy();
    expect(within(dialog).queryByText("DEMO-6")).toBeNull();
    expect(within(dialog).queryByText("DEMO-900")).toBeNull();
  });

  it("shows the owner as you and an agent by name", async () => {
    waiting = [item(1, { askedByOwner: true }), item(2)];
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    expect(within(card("DEMO-1")).getByText("you")).toBeTruthy();
    expect(within(card("DEMO-2")).getByText("claude")).toBeTruthy();
  });

  it("a conflict on a task that is no longer waiting disables the answer buttons and says so", async () => {
    mutationAnswer = () => ({ data: null, errors: [{ message: "stale", extensions: { code: "CONFLICT" } }] });
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Your answer" }), "Too late");
    await userEvent.click(within(dialog).getByRole("button", { name: "Answer, keep open" }));
    await within(dialog).findByText(/no longer waiting for you/);
    for (const name of ["Answer, keep open", "Answer and close", "Drop"]) expect(within(dialog).getByRole<HTMLButtonElement>("button", { name }).disabled).toBe(true);
    expect(within(dialog).getByRole<HTMLTextAreaElement>("textbox", { name: "Your answer" }).value).toBe("Too late");
  });

  it("answer needs a note", async () => {
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    await userEvent.click(within(dialog).getByRole("button", { name: "Answer, keep open" }));
    expect(within(dialog).getByText("Write your answer first.")).toBeTruthy();
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Your answer" }), "   ");
    await userEvent.click(within(dialog).getByRole("button", { name: "Drop" }));
    expect(hub.named("AnswerDialogMutation")).toHaveLength(0);
  });

  it("a conflict keeps the note and shows what changed", async () => {
    let n = 0;
    mutationAnswer = (v) => {
      n++;
      if (n === 1) return { data: null, errors: [{ message: "stale", extensions: { code: "CONFLICT" } }] };
      return { data: { answerWaiting: { id: String(v.id), status: "OPEN", labels: [], waitingForOwner: false, revision: Number(v.revision) + 1 } } };
    };
    taskAnswer = (v) => ({
      data: {
        node: { __typename: "Task", id: String(v.id), title: "x", status: "IN_PROGRESS", labels: ["needs-owner"], waitingForOwner: true, revision: 9, stats: { lastChange: { at: "2026-10-09T09:00:00Z", agent: "claude", session: "s-7" } } },
      },
    });
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Answer" }));
    const dialog = await screen.findByRole("dialog");
    await userEvent.type(within(dialog).getByRole("textbox", { name: "Your answer" }), "My careful answer");
    await userEvent.click(within(dialog).getByRole("button", { name: "Answer, keep open" }));
    await within(dialog).findByText(/DEMO-1 changed since you looked/);
    expect(within(dialog).getByText(/still waiting for you/)).toBeTruthy();
    expect(within(dialog).getByRole<HTMLTextAreaElement>("textbox", { name: "Your answer" }).value).toBe("My careful answer");
    expect(screen.getByRole("dialog")).toBeTruthy();
    expect(hub.named("AnswerDialogMutation")).toHaveLength(1);
    await userEvent.click(within(dialog).getByRole("button", { name: "Answer, keep open" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(hub.named("AnswerDialogMutation").map((c) => c.variables)).toEqual([
      { id: "T1", revision: 1, note: "My careful answer", outcome: "OPEN" },
      { id: "T1", revision: 9, note: "My careful answer", outcome: "OPEN" },
    ]);
  });

  it("selecting here clears the list selection", async () => {
    mount({ selected: "DEMO-5" });
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    expect(card("DEMO-1").getAttribute("aria-current")).toBeNull();
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Task 1" }));
    expect(setUrl).toHaveBeenCalledTimes(1);
    expect(setUrl.mock.calls[0]![0]).toMatchObject({ selected: null });
    expect(waitingSelection.get()).toMatchObject({ code: "DEMO-1", question: "Question 1?" });
    expect(card("DEMO-1").getAttribute("aria-current")).toBe("true");
    await userEvent.click(within(card("DEMO-1")).getByRole("button", { name: "Task 1" }));
    expect(tabs.get().active).toBe("DEMO-1");
  });

  it("nothing waiting collapses to one line", async () => {
    waiting = [];
    total = 0;
    mount();
    const island = await screen.findByRole("region", { name: "Waiting for you" });
    await within(island).findByText("Nothing is waiting");
    expect(within(island).queryAllByRole("article")).toHaveLength(0);
    expect(
      within(island)
        .getByRole("button", { name: /Expand Waiting for you/ })
        .getAttribute("aria-expanded"),
    ).toBe("false");
    expect(toolbar()).toBeNull();
  });

  it("a card names a long session by its short id, and the folded island says how many questions wait", async () => {
    waiting = [item(1, { session: "2b3c4d5e-81c8-4e1a-9a52-3d6c0b1e2f40" }), item(2)];
    total = 2;
    mount();
    const card1 = await screen.findByRole("article", { name: /^DEMO-1,/ });
    expect(card1.querySelector(".ah-session")!.textContent).toBe("2b3c4d5e");
    const island = screen.getByRole("region", { name: "Waiting for you" });
    expect(island.querySelector(".ah-island__header--ruled")).not.toBeNull();
    await userEvent.click(within(island).getByRole("button", { name: /Collapse Waiting for you/ }));
    expect(within(island).getByText("2 questions")).toBeTruthy();
  });

  it("a live answer that touches a shown task or changes the count reads the list again", async () => {
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    expect(hub.named("WaitingIslandQuery")).toHaveLength(1);
    f.emit({ changed: [{ id: "T-other", matches: true, sort: {} as never }], waiting: 2 });
    expect(hub.named("WaitingIslandQuery")).toHaveLength(1);
    waiting = [item(1, { question: "Changed?" })];
    total = 1;
    f.emit({ changed: [{ id: "T1", matches: true, sort: {} as never }], waiting: 1 });
    await screen.findByText("Changed?");
    expect(hub.named("WaitingIslandQuery")).toHaveLength(2);
    waiting = [item(1), item(3)];
    total = 2;
    f.emit({ changed: [], waiting: 2 });
    await screen.findByRole("article", { name: /^DEMO-3,/ });
    expect(toolbar()!.textContent).toBe("2");
  });

  it("while the island reads again after a live answer, its count is the answer's, as the toolbar's is", async () => {
    let held: ReturnType<typeof deferred<void>> | null = null;
    hub = fakeHub({ WaitingIslandQuery: async (v) => (held ? held.promise.then(() => page(v)) : page(v)) });
    mount();
    const island = await screen.findByRole("region", { name: "Waiting for you" });
    await waitFor(() => expect(within(island).getByText("2")).toBeTruthy());
    held = deferred<void>();
    waiting = [item(1), item(2), item(3)];
    total = 3;
    f.emit({ changed: [], waiting: 3 });
    await waitFor(() => expect(hub.named("WaitingIslandQuery")).toHaveLength(2));
    expect(within(island).getByText("3")).toBeTruthy();
    await actAsync(() => held.resolve());
    await screen.findByRole("article", { name: /^DEMO-3,/ });
    expect(within(island).getByText("3")).toBeTruthy();
  });

  it("a sign-in after a failed read reads the island again", async () => {
    let fail = true;
    hub = fakeHub({ WaitingIslandQuery: (v) => (fail ? new Response("", { status: 401 }) : page(v)) });
    session.set("signedIn");
    mount();
    await waitFor(() => expect(hub.named("WaitingIslandQuery")).toHaveLength(1));
    act(() => session.set("expired"));
    fail = false;
    act(() => newSession("signedIn"));
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    session.set("unknown");
  });

  it("more than a page: Show more reads the next 50", async () => {
    waiting = Array.from({ length: 60 }, (_, k) => item(k + 1));
    total = 60;
    mount();
    await screen.findByRole("article", { name: /^DEMO-1,/ });
    expect(screen.getAllByRole("article")).toHaveLength(50);
    await userEvent.click(screen.getByRole("button", { name: "Show 10 more" }));
    await waitFor(() => expect(screen.getAllByRole("article")).toHaveLength(60));
    expect(hub.named("WaitingIslandQuery")[1]!.variables).toMatchObject({ first: 50, after: "c49" });
    expect(screen.queryByRole("button", { name: /Show .* more/ })).toBeNull();
  });
});

describe("the card's question preview", () => {
  it("is plain text: no Markdown marks on the card (the inspector still renders it)", async () => {
    waiting = [item(1, { question: "Ship **now** or `later`?" })];
    total = 1;
    mount();
    const c = await waitFor(() => card("DEMO-1"));
    expect(c.textContent).toContain("Ship now or later?");
    expect(c.textContent).not.toMatch(/\*\*|`/);
  });
});

import { actAsync } from "../../testing/actAsync";
// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ComponentProps } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { formatDateTime } from "@agentshub/core/format/dates";
import { we, wn } from "@agentshub/core/graph/testing/walks";
import { location$, navigate, placeOf } from "../../routes";
import { changeBus } from "../../shell/changeBus";
import { projectList } from "../../shell/ProjectSwitcher";
import { session } from "../../state";
import { deferred, fakeHub, type HubHandlers } from "../fakeHub";
import { closeTab, tabs } from "../tabs";
import { TaskInspector } from "../TaskInspector";
import { TasksScreen } from "../TasksScreen";
import { asOfFromSearch, showMoment } from "./AsOfControl";
import { changesOf } from "./HistoryTab";
import { TaskCard, TaskCardPane } from "./TaskCard";

/** The card reads only the live feed and whether its tab is active. */
const pane = { live: null, active: true } as unknown as Omit<ComponentProps<typeof TaskCardPane>, "code">;

/** Sets the whole moment as one input: typing it key by key took the test past its timeout under parallel load. */
async function enter(input: HTMLElement, moment: string) {
  await userEvent.clear(input);
  await userEvent.paste(moment);
}

const created = "2026-10-01T09:00:00Z";
const thenAt = "2026-10-03T14:20:00Z";

const live = {
  title: "Fix the build",
  status: "OPEN",
  priority: "P2",
  description: "Old text",
  labels: [] as string[],
  type: "task",
};

const cardNode = (over: Record<string, unknown> = {}) => ({
  id: "T-142",
  rowId: 142,
  displayId: "DEMO-142",
  type: live.type,
  title: live.title,
  status: live.status,
  storedStatus: live.status,
  isBlocked: false,
  priority: live.priority,
  size: null,
  hours: null,
  description: live.description,
  design: null,
  acceptance: null,
  deferUntil: "2026-10-12T00:00:00Z",
  dueAt: null,
  externalSystem: null,
  externalId: null,
  claimedBy: null,
  labels: live.labels,
  waitingForOwner: false,
  revision: 4,
  createdAt: created,
  updatedAt: "2026-10-09T10:05:00Z",
  blockedReason: [],
  work: false,
  project: { id: "P-DEMO", key: "DEMO", name: "DemoSandbox", colourSlot: 3, work: false, confirmed: true },
  stats: { created: { at: created, agent: "owner", session: null }, lastChange: { at: "2026-10-09T10:05:00Z", agent: "owner", session: null, account: null, model: null } },
  links: { totalCount: 0, items: [] },
  notes: { totalCount: 0, edges: [], pageInfo: { endCursor: null, hasNextPage: false, hasPreviousPage: false, startCursor: null } },
  ...over,
});

const link = (linkId: number, code: string, title: string | null, status: string | null, type = "related") => ({
  linkId,
  type,
  outgoing: true,
  readiness: type === "blocks",
  otherDisplayId: code,
  otherTitle: title,
  otherStatus: status,
});

const version = (over: Record<string, unknown> = {}) => ({
  seq: 7,
  at: thenAt,
  revision: 2,
  title: live.title,
  type: live.type,
  status: live.status,
  priority: live.priority,
  size: null,
  hours: null,
  description: live.description,
  design: null,
  acceptance: null,
  deferUntil: "2026-10-12T00:00:00.000Z",
  dueAt: null,
  labels: live.labels,
  links: [],
  ...over,
});

const asOfCard =
  (then: Record<string, unknown> | null, nowLinks: { linkId: number; other: { id: string; status: string } | null }[] = []) =>
  (v: Record<string, unknown>) => ({
    data: {
      task: {
        ...cardNode(),
        links: { items: nowLinks },
        asOf: new Date(String(v.at)).getTime() >= new Date(created).getTime() ? then : null,
      },
    },
  });

const versionsAnswer = (created = "2026-10-01T09:00:00Z", totalCount = 4) => ({
  data: {
    task: {
      id: "T-142",
      rowId: 142,
      createdAt: created,
      history: {
        totalCount,
        edges: [
          { node: { seq: 30, kind: "task", by: { at: "2026-10-09T10:05:00Z", agent: "owner" } } },
          { node: { seq: 29, kind: "note", by: { at: "2026-10-08T10:05:00Z", agent: "claude" } } },
          { node: { seq: 20, kind: "task", by: { at: thenAt, agent: "claude" } } },
          { node: { seq: 10, kind: "task", by: { at: created, agent: "owner" } } },
        ],
      },
    },
  },
});

let hub: ReturnType<typeof fakeHub>;
const handlers = (more: HubHandlers = {}): HubHandlers => ({
  TaskCardQuery: () => ({ data: { task: cardNode() } }),
  AsOfControlQuery: () => versionsAnswer(),
  AsOfCardQuery: asOfCard(version()),
  ...more,
});

beforeEach(() => {
  hub = fakeHub(handlers());
});
afterEach(() => {
  vi.useRealTimers();
  cleanup();
  navigate("/", true);
  for (const x of tabs.get().open) closeTab(x.id);
});

/** Runs pending answers and timers within `ms` on fake time, then hands the clock back (userEvent needs real
 * timers). */
const wait = async (ms = 30) => {
  // A test with its own fake date keeps its fakes: only the pending answers run.
  if (vi.isFakeTimers()) return void (await act(() => vi.advanceTimersByTimeAsync(0)));
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "Date"] });
  try {
    await act(() => vi.advanceTimersByTimeAsync(ms));
  } finally {
    vi.useRealTimers();
  }
};
const banner = (at = thenAt) => `Viewing DEMO-142 as of ${formatDateTime(new Date(at))} (read-only)`;
const asOfParam = () => new URLSearchParams(location$.get().split("?")[1] ?? "").get("asof");

describe("the as-of address", () => {
  it("accepts an instant with its offset and nothing else", () => {
    expect(asOfFromSearch("asof=2026-10-03T14%3A20%3A00Z")).toBe("2026-10-03T14:20:00Z");
    expect(asOfFromSearch("x=1&asof=2026-10-03T14%3A20%3A00.000%2B03%3A00")).toBe("2026-10-03T14:20:00.000+03:00");
    expect(asOfFromSearch("asof=2026-10-03")).toBeNull();
    expect(asOfFromSearch("asof=2026-10-03T14:20:00")).toBeNull(); // No offset: the server would read it differently.
    expect(asOfFromSearch("asof=2026-02-30T14:20:00Z")).toBeNull();
    expect(asOfFromSearch("asof=1")).toBeNull();
    expect(asOfFromSearch("")).toBeNull();
  });
});

describe("task card: as-of view (D117)", () => {
  it("as-of is read-only", async () => {
    const view = render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByText(banner());
    await screen.findByRole("heading", { name: "Fix the build" });
    await userEvent.keyboard("e");
    await userEvent.keyboard("s");
    await userEvent.keyboard("p");
    await userEvent.keyboard("n");
    await userEvent.keyboard("l");
    await wait();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(screen.queryByRole("menu")).toBeNull();
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(view.container.querySelector("textarea, input")).toBeNull();
    expect(screen.queryByRole("button", { name: /change/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Edit|Add link|Add note|Save/ })).toBeNull();
    expect(hub.named("TaskCardQuery")).toEqual([]);
  });

  it("as-of links show the status then", async () => {
    hub = fakeHub(
      handlers({
        AsOfCardQuery: asOfCard(version({ links: [link(1, "DEMO-9", "Title of DEMO-9", "IN_PROGRESS", "blocks"), link(2, "DEMO-7", "Title of DEMO-7", "OPEN")] }), [
          { linkId: 1, other: { id: "T-9", status: "DONE" } },
          { linkId: 2, other: { id: "T-7", status: "OPEN" } },
        ]),
      }),
    );
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    const links = await screen.findByRole("region", { name: "Links" });
    const nine = within(links).getByText("Title of DEMO-9").closest("button")!;
    expect(nine.textContent).toContain("in progress");
    expect(nine.textContent).toContain("then; now done");
    const seven = within(links).getByText("Title of DEMO-7").closest("button")!;
    expect(seven.textContent).toContain("open");
    expect(seven.textContent).toContain("then");
    expect(seven.textContent).not.toContain("now");
    expect(hub.named("AsOfCardQuery")[0]!.variables).toEqual({ code: "DEMO-142", at: thenAt });
  });

  it("a redacted link shows its id only", async () => {
    hub = fakeHub(handlers({ AsOfCardQuery: asOfCard(version({ links: [link(3, "XY-3", null, null)] }), [{ linkId: 3, other: null }]) }));
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    const links = await screen.findByRole("region", { name: "Links" });
    const hidden = within(links).getByRole("list", { name: "Not visible here" });
    expect(hidden.textContent).toContain("XY-3");
    expect(within(links).queryByRole("button")).toBeNull();
    expect(links.textContent).not.toContain("null");
  });

  it("back to now restores the live card", async () => {
    navigate(`/tasks/DEMO-142?asof=${encodeURIComponent(thenAt)}`, true);
    hub = fakeHub(handlers({ AsOfCardQuery: asOfCard(version({ title: "Old title" })) }));
    render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Old title" });
    expect(screen.queryByRole("button", { name: /Edit/ })).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Back to now" }));
    expect(asOfParam()).toBeNull();
    expect(location$.get()).toBe("/tasks/DEMO-142");
    await screen.findByRole("heading", { name: "Fix the build" });
    expect(screen.getAllByRole("button", { name: /Edit/ }).length).toBeGreaterThan(0);
    expect(screen.queryByText(/read-only/)).toBeNull();
    expect(screen.getByRole("button", { name: "As of: now" })).toBeTruthy();
  });

  it("Esc is back to now, but not inside a field", async () => {
    navigate(`/tasks/DEMO-142?x=1&asof=${encodeURIComponent(thenAt)}`, true);
    render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await screen.findByText(banner());
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(location$.get()).toBe("/tasks/DEMO-142?x=1"));
    await screen.findByRole("heading", { name: "Fix the build" });
  });

  it("a moment before the task existed says so, with the way back", async () => {
    const before = "2026-09-01T00:00:00Z";
    navigate(`/tasks/DEMO-142?asof=${encodeURIComponent(before)}`, true);
    render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await screen.findByText(`DEMO-142 did not exist yet at ${formatDateTime(new Date(before))}.`);
    await userEvent.click(screen.getAllByRole("button", { name: "Back to now" }).at(-1)!);
    await screen.findByRole("heading", { name: "Fix the build" });
  });

  it("changed since chips only on differing fields", async () => {
    hub = fakeHub(handlers({ AsOfCardQuery: asOfCard(version({ title: "Old title", priority: "P0", labels: ["needs-owner"] })) }));
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Old title" });
    // Title, priority and labels differ; status, description and defer date (same instant, written another way) do
    // not.
    expect(screen.getAllByText("changed since")).toHaveLength(3);
    const title = screen.getByRole("region", { name: "Title" });
    expect(within(title).getAllByText("changed since")).toHaveLength(1);
    expect(within(title).getByText("changed since").closest("[title]")!.getAttribute("title")).toBe("Now: Fix the build");
    expect(within(screen.getByRole("region", { name: "Description" })).queryByText("changed since")).toBeNull();
    expect(within(screen.getByRole("region", { name: "Deferred until" })).queryByText("changed since")).toBeNull();
    expect(screen.getByText("P0")).toBeTruthy();
  });

  it("a text field that differs carries the chip too", async () => {
    hub = fakeHub(handlers({ AsOfCardQuery: asOfCard(version({ description: "Older text", deferUntil: null })) }));
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByText("Older text");
    expect(screen.getAllByText("changed since")).toHaveLength(2);
    expect(within(screen.getByRole("region", { name: "Description" })).getAllByText("changed since")).toHaveLength(1);
    expect(within(screen.getByRole("region", { name: "Deferred until" })).getAllByText("changed since")).toHaveLength(1);
  });
});

describe("the as-of control", () => {
  const open = async () => {
    await userEvent.click(await screen.findByRole("button", { name: "As of: now" }));
    return screen.findByRole("menu");
  };
  const act2 = async (el: HTMLElement) => {
    await userEvent.click(el);
    await userEvent.click(el);
  };

  it("a preset before creation is disabled with the sentence", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-10-09T10:30:00Z"));
    hub = fakeHub(handlers({ AsOfControlQuery: () => versionsAnswer("2026-10-05T00:00:00Z") }));
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await waitFor(() => expect(hub.named("AsOfControlQuery")).toHaveLength(1));
    await wait();
    const menu = await open();
    const week = within(menu).getByRole("menuitem", { name: /A week ago/ });
    expect(week.getAttribute("aria-disabled")).toBe("true");
    expect(week.textContent).toContain("Before DEMO-142 existed");
    const hour = within(menu).getByRole("menuitem", { name: /1 h ago/ });
    expect(hour.getAttribute("aria-disabled")).toBeNull();
    expect(hour.textContent).toContain(formatDateTime(new Date("2026-10-09T09:30:00Z")));
    expect(within(menu).getByRole("menuitem", { name: /Yesterday/ }).textContent).toContain(formatDateTime(new Date(2026, 9, 8, new Date("2026-10-09T10:30:00Z").getHours(), new Date("2026-10-09T10:30:00Z").getMinutes())));
    await act2(week);
    expect(asOfParam()).toBeNull();
    await act2(within(menu).getByRole("menuitem", { name: /1 h ago/ }));
    expect(asOfParam()).toBe("2026-10-09T09:30:00.000Z");
  });

  it("Alt+H opens the menu: Date and time..., the presets, Now, then the versions", async () => {
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await waitFor(() => expect(hub.named("AsOfControlQuery")).toHaveLength(1));
    await wait();
    await userEvent.keyboard("{Alt>}h{/Alt}");
    const menu = await screen.findByRole("menu");
    const names = within(menu)
      .getAllByRole("menuitem")
      .map((i) => i.textContent.replace(/\d\d\.\d\d\.\d{4} \d\d:\d\d(:\d\d)?/g, "<t>"));
    expect(names).toEqual(["Date and time...", "1 h ago<t>", "Yesterday<t>", "A week ago<t>", "Now", "<t>owner", "<t>claude", "<t>owner"]);
  });

  it("moments read DD.MM.YYYY HH:mm; the version menu adds seconds only where two versions share a minute", async () => {
    expect(showMoment("2026-10-03T14:20:37.120Z")).toBe(formatDateTime(new Date("2026-10-03T14:20:37.120Z")));
    expect(showMoment("2026-10-03T14:20:37.120Z")).not.toMatch(/\d\d:\d\d:\d\d/);
    const twins = versionsAnswer();
    twins.data.task.history.edges = [
      { node: { seq: 31, kind: "task", by: { at: "2026-10-09T10:05:40Z", agent: "claude" } } },
      { node: { seq: 30, kind: "task", by: { at: "2026-10-09T10:05:10Z", agent: "owner" } } },
      { node: { seq: 20, kind: "task", by: { at: thenAt, agent: "claude" } } },
    ];
    hub = fakeHub(handlers({ AsOfControlQuery: () => twins }));
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await waitFor(() => expect(hub.named("AsOfControlQuery")).toHaveLength(1));
    await wait();
    await userEvent.keyboard("{Alt>}h{/Alt}");
    const menu = await screen.findByRole("menu");
    const versions = within(menu)
      .getAllByRole("menuitem")
      .slice(-3)
      .map((i) => i.textContent);
    expect(versions[0]).toContain(formatDateTime(new Date("2026-10-09T10:05:40Z"), true));
    expect(versions[1]).toContain(formatDateTime(new Date("2026-10-09T10:05:10Z"), true));
    expect(versions[2]).toContain(formatDateTime(new Date(thenAt)));
    expect(versions[2]).not.toMatch(/\d\d:\d\d:\d\d/);
  });

  it("Alt+H inside a dialog does not open the menu", async () => {
    render(
      <>
        <TaskCard code="DEMO-142" asOf={null} />
        <div role="dialog" aria-label="Add link">
          <button type="button">Inside</button>
        </div>
      </>,
      { wrapper: hub.wrapper },
    );
    await screen.findByRole("heading", { name: "Fix the build" });
    await waitFor(() => expect(hub.named("AsOfControlQuery")).toHaveLength(1));
    await wait();
    screen.getByRole("button", { name: "Inside" }).focus();
    await userEvent.keyboard("{Alt>}h{/Alt}");
    await wait();
    expect(screen.queryByRole("menu")).toBeNull();
  });

  it("a version sets the address, the arrows step between versions and next from the newest is now", async () => {
    render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await waitFor(() => expect(screen.getByRole("button", { name: "Previous version" }).hasAttribute("disabled")).toBe(false));
    expect(screen.getByRole("button", { name: "Next version" }).hasAttribute("disabled")).toBe(true);
    await userEvent.click(screen.getByRole("button", { name: "Previous version" }));
    expect(asOfParam()).toBe(thenAt);
    await screen.findByText(banner());
    await userEvent.click(screen.getByRole("button", { name: "Previous version" }));
    expect(asOfParam()).toBe(created);
    await waitFor(() => expect(screen.getByRole("button", { name: "Previous version" }).hasAttribute("disabled")).toBe(true));
    await userEvent.click(screen.getByRole("button", { name: "Next version" }));
    expect(asOfParam()).toBe(thenAt);
    await userEvent.click(screen.getByRole("button", { name: "Next version" }));
    expect(asOfParam()).toBe("2026-10-09T10:05:00Z");
    await userEvent.click(screen.getByRole("button", { name: "Next version" }));
    expect(asOfParam()).toBeNull();
    await screen.findByRole("heading", { name: "Fix the build" });
  });

  it("a typed DD.MM.YYYY HH:mm sets the address; a wrong one and one before creation cannot be shown", async () => {
    render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await wait();
    const menu = await open();
    await act2(within(menu).getByRole("menuitem", { name: "Date and time..." }));
    const dialog = await screen.findByRole("dialog");
    const input = within(dialog).getByLabelText("Date and time");
    const show = within(dialog).getByRole("button", { name: "Show" });
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "31.02.2026 10:00");
    expect(within(dialog).getByText("Type a date and time as DD.MM.YYYY HH:mm.")).toBeTruthy();
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "30.09.2026 10:00");
    expect(within(dialog).getByText("Before DEMO-142 existed")).toBeTruthy();
    expect(show.hasAttribute("disabled")).toBe(true);
    await enter(input, "03.10.2026 14:20");
    expect(show.hasAttribute("disabled")).toBe(false);
    await userEvent.click(show);
    expect(asOfParam()).toBe(new Date(2026, 9, 3, 14, 20).toISOString());
  });
});

const entries = (from: number, n: number) =>
  Array.from({ length: n }, (_, i) => {
    const seq = from - i;
    return {
      cursor: `c${seq}`,
      node: {
        seq,
        kind: "task",
        op: "update",
        by: { at: new Date(Date.UTC(2026, 9, 9, 10, 0, 0) - (30 - seq) * 60_000).toISOString(), agent: seq % 2 ? "claude" : "owner", session: seq % 2 ? "s-42" : null, account: null, model: null, tokens: null },
        changes: [{ field: "priority", from: "P3", to: "P2" }],
        text: null,
        cause: null,
      },
    };
  });
const historyOf = (edges: ReturnType<typeof entries>, hasNextPage: boolean, totalCount = 25) => ({
  totalCount,
  edges,
  pageInfo: { hasNextPage, hasPreviousPage: false, startCursor: edges[0]?.cursor ?? null, endCursor: edges.at(-1)?.cursor ?? null },
});
const taskWithHistory = (history: ReturnType<typeof historyOf>) => ({ __typename: "Task", id: "T-142", rowId: 142, displayId: "DEMO-142", history });

describe("task card: history", () => {
  const openHistory = async () => {
    await userEvent.click(await screen.findByRole("tab", { name: "History" }));
  };

  it("history pages by 20 and says the count", async () => {
    hub = fakeHub(
      handlers({
        HistoryTabQuery: () => ({ data: { task: taskWithHistory(historyOf(entries(25, 20), true)) } }),
        HistoryTabPaginationQuery: () => ({ data: { node: taskWithHistory(historyOf(entries(5, 5), false)) } }),
      }),
    );
    const view = render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await openHistory();
    await screen.findByText("20 of 25 versions");
    expect(view.container.querySelectorAll(".ah-hist")).toHaveLength(20);
    expect(within(view.container.querySelector(".ah-hist")!).getByText("current")).toBeTruthy();
    expect(view.container.querySelectorAll(".ah-hist--selected")).toHaveLength(0);
    await userEvent.click(screen.getByRole("button", { name: "Show more (5 left)" }));
    await screen.findByText("25 of 25 versions");
    expect(view.container.querySelectorAll(".ah-hist")).toHaveLength(25);
    expect(screen.queryByRole("button", { name: /Show more/ })).toBeNull();
    expect(hub.named("HistoryTabPaginationQuery")[0]!.variables).toMatchObject({ id: "T-142", count: 20, cursor: "c6", field: null, author: null });
    expect(hub.named("HistoryTabQuery")).toHaveLength(1);
  });

  it("filters by the field changed and by the author's kind", async () => {
    hub = fakeHub(
      handlers({
        HistoryTabQuery: () => ({ data: { task: taskWithHistory(historyOf(entries(25, 20), true)) } }),
        HistoryTabPaginationQuery: (v) => ({ data: { node: taskWithHistory(historyOf(entries(25, v.author ? 3 : 20), false, v.author ? 3 : 20)) } }),
      }),
    );
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await openHistory();
    await screen.findByText("20 of 25 versions");
    await userEvent.click(screen.getByRole("button", { name: "Status" }));
    await waitFor(() => expect(hub.named("HistoryTabPaginationQuery").at(-1)!.variables).toMatchObject({ field: "status", author: null }));
    await userEvent.click(screen.getByRole("radio", { name: "Agents" }));
    await waitFor(() => expect(hub.named("HistoryTabPaginationQuery").at(-1)!.variables).toMatchObject({ field: "status", author: "AGENT" }));
    await screen.findByText("3 of 3 versions");
    // A filtered list has no "current" row: the newest of all is not necessarily in it.
    expect(screen.queryByText("current")).toBeNull();
  });

  it("View as of this sets the address and the viewed version is marked", async () => {
    hub = fakeHub(
      handlers({
        HistoryTabQuery: () => ({ data: { task: taskWithHistory(historyOf(entries(25, 20), true)) } }),
      }),
    );
    const view = render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await openHistory();
    await screen.findByText("20 of 25 versions");
    const third = view.container.querySelectorAll<HTMLElement>(".ah-hist")[2]!;
    await userEvent.click(within(third).getByRole("button", { name: "View as of this" }));
    const at = entries(25, 20)[2]!.node.by.at;
    expect(asOfParam()).toBe(at);
    await screen.findByText(banner(at));
    await waitFor(() => expect(view.container.querySelectorAll(".ah-hist--selected")).toHaveLength(1));
    expect(within(view.container.querySelector<HTMLElement>(".ah-hist--selected")!).getByText("Viewing this version")).toBeTruthy();
  });

  it("in the as-of view another version shows that version and the viewed one goes back to now", async () => {
    hub = fakeHub(
      handlers({
        HistoryTabQuery: () => ({ data: { task: taskWithHistory(historyOf(entries(25, 20), true)) } }),
      }),
    );
    const view = render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await openHistory();
    await screen.findByText("20 of 25 versions");
    const row = (i: number) => view.container.querySelectorAll<HTMLElement>(".ah-hist")[i]!;
    await userEvent.click(within(row(2)).getByRole("button", { name: "View as of this" }));
    await screen.findByText(banner(entries(25, 20)[2]!.node.by.at));
    const fifth = entries(25, 20)[5]!.node.by.at;
    await userEvent.click(within(row(5)).getByRole("button", { name: "View as of this" }));
    expect(asOfParam()).toBe(fifth);
    await screen.findByText(banner(fifth));
    const viewing = await waitFor(() => within(row(5)).getByRole("button", { name: "Viewing this version" }));
    expect(row(5).getAttribute("aria-current")).toBe("true");
    expect(row(2).getAttribute("aria-current")).toBeNull();
    expect(within(row(2)).getByRole("button", { name: "View as of this" })).toBeTruthy();
    await userEvent.click(viewing);
    expect(asOfParam()).toBeNull();
    await waitFor(() => expect(screen.queryByText(banner(fifth))).toBeNull());
    expect(view.container.querySelectorAll(".ah-hist--selected")).toHaveLength(0);
  });

  it("the rows read by their kind", () => {
    const row = { op: "update", changes: [], text: null, cause: null };
    expect(changesOf({ ...row, kind: "note", text: "hello" })).toEqual([{ field: "Note", note: "hello" }]);
    expect(changesOf({ ...row, kind: "label", text: "+needs-owner" })).toEqual([{ field: "Label", note: "+needs-owner" }]);
    expect(changesOf({ ...row, kind: "link", text: "blocks DEMO-2" })).toEqual([{ field: "Link", note: "blocks DEMO-2" }]);
    expect(changesOf({ ...row, kind: "readiness", op: "blocked", cause: "DEMO-2" })).toEqual([{ field: "Readiness", note: "Blocked by DEMO-2" }]);
    expect(changesOf({ ...row, kind: "readiness", op: "unblocked" })).toEqual([{ field: "Readiness", note: "Unblocked" }]);
    expect(
      changesOf({
        ...row,
        kind: "task",
        changes: [
          { field: "status", from: "open", to: "done" },
          { field: "dueAt", from: null, to: "2026-10-12T08:00:00Z" },
          { field: "description", from: "a", to: "b" },
        ],
      }),
    ).toEqual([
      { field: "Status", from: "open", to: "done" },
      { field: "Due", from: "Not set", to: formatDateTime(new Date("2026-10-12T08:00:00Z")) },
      { field: "Description", diff: { from: "a", to: "b" } },
    ]);
  });
});

const graphAnswer = () => {
  const node = (ref: string, label: string) => ({ id: `gn:${ref}`, ...wn(ref, { label }), fact: null, task: null });
  const nodes = [node("task:DEMO-142", "Fix the build"), node("task:DEMO-9", "Title of DEMO-9"), node("fact:f-1", "Build rules")];
  return {
    data: {
      graphWalk: {
        focus: nodes[0],
        nodes,
        edges: [we("1", "task:DEMO-9", "task:DEMO-142", "blocks"), we("2", "task:DEMO-142", "fact:f-1", "cites")],
        rules: [
          { kind: "blocks", direction: "BOTH" },
          { kind: "cites", direction: "BOTH" },
        ],
        nodesCapped: false,
        edgesTotal: 2,
        edgesCapped: false,
        readAt: "2026-10-10T10:00:00Z",
      },
    },
  };
};

describe("the inspector of an open card", () => {
  const inspected = {
    id: "T-142",
    displayId: "DEMO-142",
    title: "Fix the build",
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
  };
  const strip = () => ({
    data: {
      task: {
        id: "T-142",
        rowId: 142,
        stats: {
          created: { at: created, agent: "owner", session: null, account: null, model: null },
          lastChange: { at: "2026-10-09T10:05:00Z", agent: "claude", session: "s-42", account: "acct-1", model: "opus" },
          versions: 9,
          agentTokens: 1200,
        },
      },
    },
  });

  beforeEach(() => {
    projectList.set(null);
    hub = fakeHub({
      TaskInspectorTaskQuery: () => ({ data: { task: inspected } }),
      ProvenanceStripQuery: strip,
      useGraphWalkQuery: graphAnswer,
      AsOfCardQuery: asOfCard(version({ title: "Old title", status: "WAITING" })),
    });
  });

  it("the provenance strip names who created and who changed last; the graph snippet draws the 1-hop diagram in the task's project", async () => {
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    const prov = await screen.findByRole("region", { name: "Provenance" });
    expect(within(prov).getByText("claude")).toBeTruthy();
    expect(within(prov).getByText("s-42")).toBeTruthy();
    expect(within(prov).getByText("opus")).toBeTruthy();
    expect(within(prov).getByText("Revision").nextElementSibling!.textContent).toBe("9");
    expect(within(prov).getByText("Agent tokens").nextElementSibling!.textContent).toBe("1200");
    const list = await screen.findByRole("region", { name: "Graph neighbours" });
    await waitFor(() => expect(list.querySelectorAll(".ah-diagram [data-node]")).toHaveLength(3));
    expect(within(list).getByText("Build rules")).toBeTruthy();
    expect(within(list).getByRole("button", { name: "Open in graph" })).toBeTruthy();
    expect(hub.named("useGraphWalkQuery")[0]?.variables).toMatchObject({ focus: "task:DEMO-142", mode: "NEIGHBOURHOOD", depth: 1, scope: { project: "DEMO", org: null } });
  });

  it("a part that cannot be read leaves the rest of the inspector alone", async () => {
    hub = fakeHub({ TaskInspectorTaskQuery: () => ({ data: { task: inspected } }) });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await wait();
    expect(screen.queryByRole("region", { name: "Provenance" })).toBeNull();
    await screen.findByText(/The graph could not be read/);
    expect(screen.queryByText("No links in the graph yet")).toBeNull();
  });

  it("with the card as of a moment the inspector shows the same moment", async () => {
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Old title" });
    expect(screen.getByText(`As of ${formatDateTime(new Date(thenAt))}`)).toBeTruthy();
    expect(screen.getByText("waiting for owner")).toBeTruthy();
    await screen.findByRole("region", { name: "Provenance" });
    await wait();
    expect(hub.named("useGraphWalkQuery")).toHaveLength(0);
    expect(screen.queryByRole("region", { name: "Graph neighbours" })).toBeNull();
  });

  it("a new version of the task on the bus reads the strip again", async () => {
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await screen.findByRole("region", { name: "Provenance" });
    expect(hub.named("ProvenanceStripQuery")).toHaveLength(1);
    act(() => changeBus.emit({ seq: 5, truncated: false, entity: "task", entityId: 142, op: "update", at: "2026-10-09T10:06:00Z", agent: "claude", session: "s-42" }));
    await waitFor(() => expect(hub.named("ProvenanceStripQuery")).toHaveLength(2));
    act(() => changeBus.emit({ seq: 6, truncated: false, entity: "task", entityId: 7, op: "update", at: "2026-10-09T10:07:00Z", agent: null, session: null }));
    await wait();
    expect(hub.named("ProvenanceStripQuery")).toHaveLength(2);
  });
});

const down = () => new Response("down", { status: 502 });

describe("the as-of view keeps the live card's draft", () => {
  it("an open editor's draft survives an as-of moment and Back to now, and nothing is sent", async () => {
    navigate("/tasks/DEMO-142", true);
    render(<TaskCardPane {...pane} code="DEMO-142" />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await userEvent.click(within(screen.getByRole("region", { name: "Description" })).getByRole("button", { name: /Edit/ }));
    await userEvent.type(within(screen.getByRole("region", { name: "Description" })).getByRole("textbox"), " plus");
    await waitFor(() => expect(screen.getByRole("button", { name: "Previous version" }).hasAttribute("disabled")).toBe(false));
    await userEvent.click(screen.getByRole("button", { name: "Previous version" }));
    await screen.findByText(banner());
    await userEvent.keyboard("e");
    await wait();
    expect(screen.queryByRole("textbox", { name: "Title" })).toBeNull();
    await userEvent.click(screen.getByRole("button", { name: "Back to now" }));
    await waitFor(() => expect(asOfParam()).toBeNull());
    expect(within(screen.getByRole("region", { name: "Description" })).getByRole<HTMLTextAreaElement>("textbox").value).toBe("Old text plus");
    expect(hub.named("useFieldEditUpdateMutation")).toEqual([]);
  });

  it("a deep link to a moment never reads the live card behind it", async () => {
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByText(banner());
    expect(hub.named("TaskCardQuery")).toEqual([]);
  });
});

describe("a failed read of the as-of card and of History", () => {
  it("Retry on a failed as-of read reads it again", async () => {
    let fail = true;
    hub = fakeHub(handlers({ AsOfCardQuery: (v) => (fail ? down() : asOfCard(version())(v)) }));
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    const retry = await screen.findByRole("button", { name: "Retry" });
    fail = false;
    await userEvent.click(retry);
    await screen.findByRole("heading", { name: "Fix the build" });
    expect(hub.named("AsOfCardQuery")).toHaveLength(2);
  });

  it("a sign-in after a failed as-of read reads it again", async () => {
    let fail = true;
    hub = fakeHub(handlers({ AsOfCardQuery: (v) => (fail ? down() : asOfCard(version())(v)) }));
    session.set("expired");
    render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByRole("button", { name: "Retry" });
    fail = false;
    act(() => session.set("signedIn"));
    await screen.findByRole("heading", { name: "Fix the build" });
  });

  it("another moment after a failed read reads that moment", async () => {
    const other = "2026-10-05T00:00:00Z";
    hub = fakeHub(handlers({ AsOfCardQuery: (v) => (v.at === thenAt ? down() : asOfCard(version({ title: "Other moment" }))(v)) }));
    const view = render(<TaskCard code="DEMO-142" asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByRole("button", { name: "Retry" });
    view.rerender(<TaskCard code="DEMO-142" asOf={other} />);
    await screen.findByRole("heading", { name: "Other moment" });
    expect(screen.queryByRole("button", { name: "Retry" })).toBeNull();
  });

  const historyHub = (failing: () => boolean) => fakeHub(handlers({ HistoryTabQuery: () => (failing() ? down() : { data: { task: taskWithHistory(historyOf(entries(25, 3), false, 3)) } }) }));

  it("Retry on a failed History read reads it again", async () => {
    let fail = true;
    hub = historyHub(() => fail);
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await userEvent.click(await screen.findByRole("tab", { name: "History" }));
    const retry = await screen.findByRole("button", { name: "Retry" });
    fail = false;
    await userEvent.click(retry);
    await screen.findByText("3 of 3 versions");
    expect(hub.named("HistoryTabQuery")).toHaveLength(2);
  });

  it("a sign-in after a failed History read reads it again", async () => {
    let fail = true;
    hub = historyHub(() => fail);
    session.set("expired");
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await userEvent.click(await screen.findByRole("tab", { name: "History" }));
    await screen.findByRole("button", { name: "Retry" });
    fail = false;
    act(() => session.set("signedIn"));
    await screen.findByText("3 of 3 versions");
  });
});

describe("B on a card shown as of a moment", () => {
  it("keeps the moment (B is no key on a card tab)", async () => {
    projectList.set(null);
    hub = fakeHub(
      handlers({
        ProjectSwitcherQuery: () => ({ data: { projects: { edges: [], pageInfo: { hasNextPage: false } } } }),
        TaskTreeCountsQuery: () => ({ data: { viewCounts: [], waitingForMe: { totalCount: 0 } } }),
        TaskInspectorTaskQuery: () => ({
          data: {
            task: {
              id: "T-142",
              displayId: "DEMO-142",
              title: "Fix the build",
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
            },
          },
        }),
      }),
    );
    Object.defineProperty(window, "innerWidth", { configurable: true, value: 1920 });
    navigate(`/tasks/DEMO-142?asof=${encodeURIComponent(thenAt)}`, true);
    render(
      <TasksScreen place={placeOf("/tasks/DEMO-142")}>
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
    await screen.findByText(banner());
    fireEvent.keyDown(document.body, { key: "b" });
    expect(location$.get()).not.toContain("view=board");
    expect(asOfParam()).toBe(thenAt);
    expect(screen.getByText(banner())).toBeTruthy();
  });
});

describe("a read that failed says so", () => {
  const inspected = {
    id: "T-142",
    displayId: "DEMO-142",
    title: "Fix the build",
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
  };
  const stats = {
    created: { at: created, agent: "owner", session: null, account: null, model: null },
    lastChange: { at: "2026-10-09T10:05:00Z", agent: "claude", session: "s-42", account: null, model: null },
    versions: 9,
    agentTokens: 0,
  };

  it("the inspector says could not read, not does not exist", async () => {
    hub = fakeHub({ TaskInspectorTaskQuery: down });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 could not be read.");
    expect(screen.queryByText(/does not exist/)).toBeNull();
  });

  it("the inspector reads again after a sign-in that follows a failed read", async () => {
    let fail = true;
    session.set("expired");
    hub = fakeHub({ TaskInspectorTaskQuery: () => (fail ? down() : { data: { task: inspected } }) });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 could not be read.");
    fail = false;
    act(() => session.set("signedIn"));
    await screen.findByText("Fix the build");
    // Only the task's own line is asserted: the strip and the 1-hop list have no answers here.
    expect(screen.queryByText("DEMO-142 could not be read.")).toBeNull();
  });

  it("the inspector reads again when the sign-in lands before the failed read settles", async () => {
    // A sign-in the inspector had not yet subscribed to must not be lost.
    session.set("expired");
    const first = deferred<unknown>();
    let reads = 0;
    hub = fakeHub({ TaskInspectorTaskQuery: () => (++reads === 1 ? first.promise : { data: { task: inspected } }) });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await vi.waitFor(() => expect(reads).toBe(1), { timeout: 30_000 });
    act(() => session.set("signedIn"));
    await actAsync(() => first.resolve(down()));
    await screen.findByText("Fix the build");
    expect(hub.named("TaskInspectorTaskQuery")).toHaveLength(2);
  });

  it("a card part reads again when the sign-in lands before its failed read settles", async () => {
    // A sign-in while the read is still out must not be lost.
    session.set("expired");
    const first = deferred<unknown>();
    let reads = 0;
    hub = fakeHub({
      TaskInspectorTaskQuery: () => ({ data: { task: inspected } }),
      ProvenanceStripQuery: () => (++reads === 1 ? first.promise : { data: { task: { id: "T-142", rowId: 142, stats } } }),
      useGraphWalkQuery: () => graphAnswer(),
    });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await vi.waitFor(() => expect(reads).toBe(1), { timeout: 30_000 });
    act(() => session.set("signedIn"));
    await actAsync(() => first.resolve(down()));
    await screen.findByRole("region", { name: "Provenance" });
    expect(hub.named("ProvenanceStripQuery")).toHaveLength(2);
  });

  type Answer = () => unknown;
  const readers = [
    { who: "the inspector", op: "TaskInspectorTaskQuery", ok: () => ({ data: { task: inspected } }), hubOf: (a: Answer) => fakeHub({ TaskInspectorTaskQuery: a }) },
    {
      who: "a card part",
      op: "ProvenanceStripQuery",
      ok: () => ({ data: { task: { id: "T-142", rowId: 142, stats } } }),
      hubOf: (a: Answer) => fakeHub({ TaskInspectorTaskQuery: () => ({ data: { task: inspected } }), ProvenanceStripQuery: a, useGraphWalkQuery: () => graphAnswer() }),
    },
  ];
  const heldRead = async (r: (typeof readers)[number], then: Answer) => {
    session.set("expired");
    const first = deferred<unknown>();
    let reads = 0;
    hub = r.hubOf(() => (++reads === 1 ? first.promise : then()));
    const view = render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await vi.waitFor(() => expect(reads).toBe(1), { timeout: 30_000 });
    return { first, view, reads: () => reads };
  };

  for (const r of readers) {
    it(`${r.who}: a re-read that fails again stops there`, async () => {
      const held = await heldRead(r, down);
      act(() => session.set("signedIn"));
      await actAsync(() => held.first.resolve(down()));
      await vi.waitFor(() => expect(held.reads()).toBe(2), { timeout: 30_000 });
      await wait(100);
      expect(held.reads()).toBe(2);
    });

    it(`${r.who}: unmounted while the read is out, it reads no more and sets nothing`, async () => {
      const errors = vi.spyOn(console, "error");
      const held = await heldRead(r, r.ok);
      held.view.unmount();
      act(() => session.set("signedIn"));
      await actAsync(() => held.first.resolve(down()));
      await wait(100);
      expect(held.reads()).toBe(1);
      // The fixture lacks `asOf`, so Relay warns about it whatever the hook does.
      expect(errors.mock.calls.filter((c) => !String(c[0]).includes("RelayResponseNormalizer"))).toEqual([]);
    });

    it(`${r.who}: two sign-ins during one read re-read once`, async () => {
      const held = await heldRead(r, r.ok);
      act(() => session.set("signedIn"));
      act(() => session.set("expired"));
      act(() => session.set("signedIn"));
      await actAsync(() => held.first.resolve(down()));
      await vi.waitFor(() => expect(held.reads()).toBe(2), { timeout: 30_000 });
      await wait(100);
      expect(held.reads()).toBe(2);
    });

    it(`${r.who}: a sign-in during a read that succeeds reads no more`, async () => {
      const held = await heldRead(r, r.ok);
      act(() => session.set("signedIn"));
      await actAsync(() => held.first.resolve(r.ok()));
      await wait(100);
      expect(held.reads()).toBe(1);
      expect(hub.named(r.op)).toHaveLength(1);
    });
  }

  it("the as-of inspector says could not read", async () => {
    hub = fakeHub({ AsOfCardQuery: down, TaskInspectorTaskQuery: () => ({ data: { task: inspected } }) });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} asOf={thenAt} />, { wrapper: hub.wrapper });
    await screen.findByText("DEMO-142 could not be read.");
    expect(screen.queryByText(/does not exist/)).toBeNull();
  });

  it("the strip and the 1-hop list say so, and read again after a sign-in", async () => {
    let fail = true;
    session.set("expired");
    projectList.set(null);
    hub = fakeHub({
      TaskInspectorTaskQuery: () => ({ data: { task: inspected } }),
      ProvenanceStripQuery: () => (fail ? down() : { data: { task: { id: "T-142", rowId: 142, stats } } }),
      useGraphWalkQuery: () => (fail ? down() : graphAnswer()),
    });
    render(<TaskInspector selection={{ kind: "task", code: "DEMO-142" }} />, { wrapper: hub.wrapper });
    await screen.findByText("Provenance could not be read.");
    await screen.findByText(/The graph could not be read/);
    fail = false;
    act(() => session.set("signedIn"));
    await screen.findByRole("region", { name: "Provenance" });
    await screen.findByText("Build rules");
    expect(screen.queryByText(/could not be read/)).toBeNull();
  });
});

describe("the limits of the as-of control", () => {
  it("a typed moment that has not come yet is refused", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-10-09T10:30:00Z"));
    render(<TaskCard code="DEMO-142" asOf={null} />, { wrapper: hub.wrapper });
    await screen.findByRole("heading", { name: "Fix the build" });
    await wait();
    await userEvent.click(screen.getByRole("button", { name: "As of: now" }));
    const item = within(await screen.findByRole("menu")).getByRole("menuitem", { name: "Date and time..." });
    await userEvent.click(item);
    await userEvent.click(item);
    const dialog = await screen.findByRole("dialog");
    await userEvent.type(within(dialog).getByLabelText("Date and time"), "01.01.2030 10:00");
    expect(within(dialog).getByText("Pick a moment that has already passed.")).toBeTruthy();
    expect(within(dialog).getByRole("button", { name: "Show" }).hasAttribute("disabled")).toBe(true);
  });

  it("Previous version says why it stops when the list holds only the newest versions", async () => {
    hub = fakeHub(handlers({ AsOfControlQuery: () => versionsAnswer(created, 120) }));
    render(<TaskCard code="DEMO-142" asOf={created} />, { wrapper: hub.wrapper });
    await screen.findByText(banner(created));
    const prev = await screen.findByRole("button", { name: "Previous version: older ones are in History" });
    expect(prev.hasAttribute("disabled")).toBe(true);
  });

  it("Previous version at the true first version is a plain disabled button", async () => {
    render(<TaskCard code="DEMO-142" asOf={created} />, { wrapper: hub.wrapper });
    await screen.findByText(banner(created));
    await wait();
    expect(screen.getByRole("button", { name: "Previous version" }).hasAttribute("disabled")).toBe(true);
  });
});
